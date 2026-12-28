using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace GawdAwful.Handcuffs;

public sealed partial class Handcuffs
{
    sealed class Binding
    {
        public EntityPlayer Captive, Binder;
        public ItemStack Rope;
        public long EscapeAt;
        public IMountableSeat Seat;
        public EntityPlayer Carrier => Seat?.Entity as EntityPlayer;
    }

    ICoreServerAPI server;
    readonly Dictionary<long, Binding> bindings = new();
    long Now => server.World.ElapsedMilliseconds;
    Binding CarriedBy(EntityPlayer carrier) => bindings.GetValueOrDefault(carrier.WatchedAttributes.GetLong(LoadKey));

    public override void StartServerSide(ICoreServerAPI api)
    {
        server = api;
        api.Network.GetChannel(Channel).SetMessageHandler<HandRequest>(HandleRequest);
        api.ChatCommands.Create("surrender").WithDescription("Raise or lower your hands. Raised hands allow rope binding.")
            .RequiresPlayer().RequiresPrivilege(Privilege.chat).HandleWith(args => Surrender(args.Caller.Player.Entity));
        api.ChatCommands.Create("struggle").WithDescription("Work free of a rope in 30 seconds.")
            .RequiresPlayer().RequiresPrivilege(Privilege.chat).HandleWith(args => Struggle(args.Caller.Player.Entity));

        api.Event.OnPlayerInteractEntity += Interact;
        api.Event.CanUseBlock += (p, _) => !Restricted(p.Entity);
        api.Event.CanPlaceOrBreakBlock += (IServerPlayer p, BlockSelection _, out string claimant) =>
        {
            if (!Restricted(p.Entity)) { claimant = null; return true; }
            claimant = "bound hands";
            return false;
        };
        api.Event.PlayerNowPlaying += p => Reset(p.Entity);
        api.Event.PlayerDeath += (p, _) => Reset(p.Entity);
        api.Event.PlayerDisconnect += p => Reset(p.Entity);
        api.Event.RegisterGameTickListener(_ => CheckBindings(), 100);
    }

    static void Tell(EntityPlayer player, string message) =>
        (player?.Player as IServerPlayer)?.SendMessage(0, message, EnumChatType.Notification);

    static void SetState(EntityPlayer player, State state)
    {
        player.WatchedAttributes.SetInt(StateKey, (int)state);
        if (state == State.Free) player.Stats.Remove("walkspeed", Channel);
        else
        {
            player.TryStopHandAction(true, EnumItemUseCancelReason.ChangeSlot);
            player.Stats.Set("walkspeed", Channel, state == State.Surrendered ? -.25f : -.5f, false);
        }
    }

    TextCommandResult Surrender(EntityPlayer player)
    {
        if (KnockedOut(player)) return TextCommandResult.Error("You are unconscious.");
        if (Status(player) >= State.Bound) return Struggle(player);
        if (Status(player) == State.Surrendered)
        {
            SetState(player, State.Free);
            return TextCommandResult.Success("You lowered your hands.");
        }
        if (!player.Alive || player.MountedOn != null || CarriedBy(player) != null)
            return TextCommandResult.Error("Stand on your own with nobody on your shoulders first.");
        SetState(player, State.Surrendered);
        return TextCommandResult.Success("Hands up. Someone can bind you with rope. Use /surrender again to cancel.");
    }

    TextCommandResult Struggle(EntityPlayer player)
    {
        if (KnockedOut(player)) return TextCommandResult.Error("You are unconscious.");
        if (!bindings.TryGetValue(player.EntityId, out var b)) return TextCommandResult.Error("You are not tied.");
        if (b.EscapeAt == 0)
        {
            b.EscapeAt = Now + 30000;
            Tell(b.Carrier ?? b.Binder, "Your captive is working the rope loose.");
        }
        return TextCommandResult.Success($"You will break free in {Math.Ceiling((b.EscapeAt - Now) / 1000d)} seconds.");
    }

    // Do not trust the target id, selection distance or item supplied by a client.
    static bool Reach(EntityPlayer actor, Entity target)
    {
        if (target == null || !target.Alive || actor == target || actor.Pos.Dimension != target.Pos.Dimension) return false;
        var eye = actor.Pos.XYZ.Add(actor.LocalEyePos);
        var center = target.Pos.XYZ.Add(0, target.SelectionBox.Y2 * .6, 0);
        if (eye.DistanceTo(center) > 3.5) return false;
        BlockSelection block = null;
        EntitySelection hit = null;
        // The ray's length also limits the vertical search for entity feet. A short ray
        // at eye level can otherwise miss the player directly in front of us.
        var end = eye.Clone().Add(center.SubCopy(eye).Normalize().Mul(4.5));
        actor.World.RayTraceForSelection(eye, end, ref block, ref hit, null,
            e => e != actor && (e as EntityAgent)?.MountedOn?.Entity != actor &&
                 (e as EntityAgent)?.MountedOn?.Entity != target);
        return hit?.Entity == target;
    }

    void Interact(Entity target, IPlayer by, ItemSlot slot, Vec3d hit, int mode, ref EnumHandling handling)
    {
        var actor = by.Entity;
        if (Restricted(actor) || KnockedOut(actor))
        {
            handling = EnumHandling.PreventSubsequent;
            return;
        }
        if (mode != (int)EnumInteractMode.Interact || target is not EntityPlayer other || actor == other ||
            handling != EnumHandling.PassThrough || !actor.Alive || actor.MountedOn != null || CarriedBy(actor) != null) return;
        var hand = by.InventoryManager.ActiveHotbarSlot;
        if (hand.Empty && Status(other) == State.Bound)
        {
            handling = EnumHandling.PreventSubsequent;
            HandleRequest((IServerPlayer)by, new HandRequest { TargetId = other.EntityId });
            return;
        }
        if (hand.Itemstack?.Collectible.Code.ToString() != "game:rope") return;
        handling = EnumHandling.PreventSubsequent;
        if (!Reach(actor, other)) return;
        if ((Status(other) != State.Surrendered && !KnockedOut(other)) || other.MountedOn != null || bindings.ContainsKey(other.EntityId))
        {
            Tell(actor, "Only a player with raised hands or an unconscious player can be bound.");
            return;
        }
        if (hand.Itemstack.Attributes.GetInt("clothId") != 0)
        {
            Tell(actor, "Use a loose rope.");
            return;
        }
        var rope = hand.TakeOut(1);
        if (rope == null) return;
        hand.MarkDirty();
        bindings.Add(other.EntityId, new Binding { Captive = other, Binder = actor, Rope = rope });
        SetState(other, State.Bound);
        Tell(other, "Your hands are tied. Use /struggle to work free in 30 seconds.");
        Tell(actor, "Bound. Empty your hand and right-click to shoulder them, or use Untie to release.");
    }

    void HandleRequest(IServerPlayer sender, HandRequest request)
    {
        var actor = sender.Entity;
        if (actor == null || !actor.Alive || Restricted(actor) || KnockedOut(actor) || actor.MountedOn != null) return;
        if (!sender.InventoryManager.ActiveHotbarSlot.Empty)
        {
            Tell(actor, "Empty your active hand first.");
            return;
        }
        var target = server.World.GetEntityById(request.TargetId);
        var carried = CarriedBy(actor);
        var mount = target?.GetBehavior<EntityBehaviorRideable>();
        if (carried != null)
        {
            if (request.Untie) Release(carried, actor);
            else if (mount == null) PutDown(carried);
            else Load(actor, carried, mount);
            return;
        }
        if (!Reach(actor, target))
        {
            Tell(actor, "Move closer and look at a bound player or their mount.");
            return;
        }
        var b = mount != null ? bindings.Values.FirstOrDefault(x => x.Seat?.Entity == target)
                              : bindings.GetValueOrDefault(target.EntityId);
        if (b == null || b.Carrier != null)
        {
            Tell(actor, "There is no available captive here.");
            return;
        }
        if (request.Untie) Release(b, actor);
        else if (b.Captive.TryMount(new Shoulder(actor).Seats[0]))
        {
            b.Seat = b.Captive.MountedOn;
            actor.WatchedAttributes.SetLong(LoadKey, b.Captive.EntityId);
            actor.Stats.Set("walkspeed", LoadKey, -.3f, false);
            SetState(b.Captive, State.Shouldered);
            Tell(actor, "Carrying. Use Carry while aiming at a mount to load, or aim away to set down.");
        }
    }

    void Load(EntityPlayer actor, Binding b, EntityBehaviorRideable mount)
    {
        var animal = mount.entity;
        if (!Reach(actor, animal) || animal.GetBehavior<EntityBehaviorOwnable>()?.IsOwner(actor) == false)
        {
            Tell(actor, "Approach a mount you can ride.");
            return;
        }
        var seat = mount.Seats.FirstOrDefault(s => !s.CanControl && mount.CanSitOn(s));
        if (seat == null || !b.Captive.TryMount(seat))
        {
            Tell(actor, "An empty rear passenger seat is required. Fit a pillion to your elk.");
            return;
        }
        ClearShoulder(actor);
        b.Seat = seat;
        SetState(b.Captive, State.Loaded);
        Tell(actor, "Secured on the rear seat. Ride normally, then dismount and use Carry on the mount to unload.");
    }

    static void ClearShoulder(EntityPlayer actor)
    {
        if (actor == null) return;
        actor.WatchedAttributes.SetLong(LoadKey, 0);
        actor.Stats.Remove("walkspeed", LoadKey);
    }

    static void PutDown(Binding b)
    {
        var carrier = b.Carrier;
        ClearShoulder(carrier);
        if (b.Seat != null && b.Captive.MountedOn == b.Seat)
        {
            b.Captive.TryUnmount();
            if (carrier != null && b.Captive.MountedOn == null)
            {
                var world = carrier.World;
                for (int i = 0; i < 8; i++)
                {
                    var offset = EntityPos.GetViewVector(GameMath.PI, carrier.Pos.Yaw + i * GameMath.PI / 4).Mul(1.5f);
                    var spot = carrier.Pos.XYZ.Add(offset).Add(0, .02, 0);
                    if (world.CollisionTester.IsColliding(world.BlockAccessor, b.Captive.CollisionBox, spot, false)) continue;
                    if (!world.CollisionTester.IsColliding(world.BlockAccessor, b.Captive.CollisionBox, spot.Clone().Add(0,-.25,0), false)) continue;
                    // A teleport packet while the client still sees a passenger moves the carrier too.
                    world.Api.Event.RegisterCallback(_ =>
                    {
                        if (b.Captive.Alive && !b.Captive.ShouldDespawn && b.Captive.MountedOn == null &&
                            b.Captive.Pos.XYZ.DistanceTo(spot) < 4) b.Captive.TeleportTo(spot);
                    }, 200);
                    break;
                }
            }
        }
        b.Seat = null;
        SetState(b.Captive, State.Bound);
    }

    void Release(Binding b, EntityPlayer rescuer = null)
    {
        if (!bindings.Remove(b.Captive.EntityId)) return;
        PutDown(b);
        SetState(b.Captive, State.Free);
        if (rescuer == null || !rescuer.Player.InventoryManager.TryGiveItemstack(b.Rope))
            server.World.SpawnItemEntity(b.Rope, b.Captive.Pos.XYZ);
        Tell(b.Captive, "Your hands are free.");
        if (rescuer != null) Tell(rescuer, "Rope untied.");
    }

    void Reset(EntityPlayer player)
    {
        if (player == null) return;
        foreach (var b in bindings.Values.ToArray())
            if (b.Captive == player || b.Carrier == player || b.Binder == player) Release(b);
        if (Status(player) >= State.Shouldered) player.TryUnmount();
        if (Restricted(player)) SetState(player, State.Free);
        if (player.WatchedAttributes.GetLong(LoadKey) != 0) ClearShoulder(player);
    }

    void CheckBindings()
    {
        foreach (var b in bindings.Values.ToArray())
        {
            if (KnockedOut(b.Captive)) b.EscapeAt = 0;
            if (!b.Captive.Alive || (b.EscapeAt > 0 && Now >= b.EscapeAt)) { Release(b); continue; }
            if (b.Seat == null)
            {
                if (b.Captive.MountedOn != null) b.Captive.TryUnmount();
                continue;
            }
            var host = b.Seat.Entity;
            if (!host.Alive || host.ShouldDespawn || b.Carrier?.MountedOn != null ||
                b.Captive.MountedOn != b.Seat || b.Seat.Passenger != b.Captive)
            {
                PutDown(b);
                continue;
            }
            // Remote passenger physics is normally client-driven. Keep the server in sync as well.
            b.Captive.Pos.SetPos(b.Seat.SeatPosition);
            b.Captive.Pos.Motion.Set(0, 0, 0);
        }
    }
}
