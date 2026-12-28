using System;
using System.Collections.Generic;
using System.Text;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace GawdAwful.Handcuffs;

[ProtoContract]
public sealed class HandRequest
{
    [ProtoMember(1)] public long TargetId { get; set; }
    [ProtoMember(2)] public bool Untie { get; set; }
}

public sealed partial class Handcuffs : ModSystem
{
    const string Channel = "gahandcuffs";
    const string StateKey = "gahandcuffs-state";
    const string LoadKey = "gahandcuffs-carrying";
    enum State { Free, Surrendered, Bound, Shouldered, Loaded }
    static State Status(EntityPlayer player) => (State)(player?.WatchedAttributes.GetInt(StateKey) ?? 0);
    static bool KnockedOut(EntityPlayer player) => (player?.WatchedAttributes.GetLong("gako-until") ?? 0) > 0;
    static bool Restricted(EntityPlayer player) => Status(player) != State.Free;

    public override void Start(ICoreAPI api)
    {
        api.RegisterMountable(Shoulder.Code, Shoulder.Resolve);
        api.RegisterEntityBehaviorClass("gahandcuffspose", typeof(CaptivePose));
        api.Network.RegisterChannel(Channel).RegisterMessageType<HandRequest>();
        // Preserve the game's controls for regular passengers on the same seat.
        var handlers = new Dictionary<IMountableSeat, OnEntityAction>();
        api.Event.EntityMounted += (rider, seat) =>
        {
            if (seat is not EntityRideableSeat || seat.CanControl || rider is not EntityPlayer player ||
                handlers.ContainsKey(seat)) return;
            var original = seat.Controls.OnAction;
            handlers[seat] = original;
            seat.Controls.OnAction = (EnumEntityAction action, bool down, ref EnumHandling handling) =>
            {
                if (down && Status(player) >= State.Bound) handling = EnumHandling.PreventSubsequent;
                else original?.Invoke(action, down, ref handling);
            };
        };
        api.Event.EntityUnmounted += (_, seat) =>
        {
            if (handlers.Remove(seat, out var original)) seat.Controls.OnAction = original;
        };
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        AttachPillionRenderer();
        var channel = api.Network.GetChannel(Channel);
        void Register(string id, string name, GlKeys key, Action action, bool ctrl = false)
        {
            api.Input.RegisterHotKey(Channel + id, name, key, HotkeyType.CharacterControls, ctrlPressed: ctrl);
            api.Input.SetHotKeyHandler(Channel + id, _ => { action(); return true; });
        }
        void Request(bool untie) => channel.SendPacket(new HandRequest {
            TargetId = api.World.Player.CurrentEntitySelection?.Entity?.EntityId ?? 0, Untie = untie
        });
        Register("carry", "Shoulder / set down / transfer captive", GlKeys.K, () => Request(false));
        Register("untie", "Untie captive", GlKeys.U, () => Request(true));
        Register("yield", "Surrender / lower hands / struggle", GlKeys.K,
            () => api.SendChatMessage(Status(api.World.Player.Entity) >= State.Bound ? "/struggle" : "/surrender"), ctrl: true);

        api.Input.InWorldAction += (EnumEntityAction action, bool down, ref EnumHandling handling) =>
        {
            var player = api.World.Player?.Entity;
            if (!down || !Restricted(player)) return;
            if (action is EnumEntityAction.InWorldLeftMouseDown or EnumEntityAction.InWorldRightMouseDown
                or EnumEntityAction.Sprint or EnumEntityAction.Glide or EnumEntityAction.FloorSit
                || player.MountedOn != null)
                handling = EnumHandling.PreventSubsequent;
        };
        api.Event.MouseDown += e =>
        {
            if (api.World.Player?.Entity is EntityPlayer p && Restricted(p) && api.Input.MouseGrabbed)
                e.Handled = true;
        };
    }

    public sealed class CaptivePose : EntityBehavior
    {
        float elapsed;
        public CaptivePose(Entity entity) : base(entity) { }
        public override string PropertyName() => "gahandcuffspose";

        public override void GetInfoText(StringBuilder text)
        {
            if (entity.Api is not ICoreClientAPI api) return;
            string Key(string action) => api.Input.GetHotKeyByCode(Channel + action)?.CurrentMapping.ToString();
            switch (Status((EntityPlayer)entity))
            {
                case State.Surrendered:
                    text.AppendLine("Surrendered · Right-click with rope to bind");
                    break;
                case State.Bound:
                case State.Loaded:
                    text.AppendLine($"Bound · Empty hand · [{Key("carry")}] Carry · [{Key("untie")}] Untie");
                    break;
                case State.Shouldered:
                    text.AppendLine("Bound and being carried");
                    break;
            }
        }

        public override void OnGameTick(float dt)
        {
            if (entity.Api is not ICoreClientAPI api) return;
            var player = (EntityPlayer)entity;
            // Vanilla interpolation moves passengers through the host's rideable behavior.
            // A shoulder has no such behavior. Keep the remote player's culling bounds
            // at the seat even when a carrier walks far from the pickup point.
            if (player != api.World.Player?.Entity && player.MountedOn?.MountSupplier is Shoulder)
                player.Pos.SetPos(player.MountedOn.SeatPosition);

            elapsed += dt;
            if (elapsed < .1f) return;
            elapsed = 0;
            if (entity.AnimManager?.Animator == null) return;
            var state = Status(player);
            if (state != State.Free)
            {
                Pose(player, "headscratch", false);
                Pose(player, "cough", false);
            }
            Pose(player, "gahandsup", state == State.Surrendered && !KnockedOut(player));
            Pose(player, "gabound", state == State.Bound && !KnockedOut(player));
            Pose(player, "gashoulder", state == State.Shouldered);
            Pose(player, "gapillion", state == State.Loaded);
            Pose(player, "gabrace", player.WatchedAttributes.GetLong(LoadKey) != 0);
            if (player == api.World.Player?.Entity && state != State.Free)
            {
                player.Controls.Sprint = false;
                if (player.MountedOn != null) player.Controls.StopAllMovement();
            }
        }
    }

    static void Pose(EntityPlayer player, string code, bool active)
    {
        var anim = player.AnimManager;
        if (anim.ActiveAnimationsByAnimCode.ContainsKey(code) == active) return;
        if (active) anim.StartAnimation(code);
        else anim.StopAnimation(code);
    }
}
