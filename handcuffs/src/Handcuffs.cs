using System;
using System.Collections.Generic;
using System.Text;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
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
    const string FeetKey = "gahandcuffs-feet";
    const string HandsKey = "gahandcuffs-hands";
    const string EscapeKey = "gahandcuffs-escape-at";
    enum State { Free, Surrendered, Bound, Shouldered, Loaded }
    static State Status(EntityPlayer player) => (State)(player?.WatchedAttributes.GetInt(StateKey) ?? 0);
    static bool Restricted(EntityPlayer player) => Status(player) is State.Surrendered or State.Shouldered or State.Loaded ||
        HandsBound(player);
    static bool FeetBound(EntityPlayer player) => player?.WatchedAttributes.GetBool(FeetKey) == true;
    static bool HandsBound(EntityPlayer player) => player?.WatchedAttributes.GetBool(HandsKey) == true;
    static bool AimAtFeet(EntityPlayer actor, EntityPlayer target, Vec3d hit)
    {
        if (!FeetBound(target)) return hit.Y < target.SelectionBox.Y2 * .35;
        // The selection ray often enters the top of the box before reaching the
        // visible ankles. Project that ray down to ankle height for the limb check.
        var eye = actor.Pos.XYZ.Add(actor.LocalEyePos).Sub(target.Pos.XYZ);
        double alongRay = 0;
        if (hit.Y > .12 && eye.Y > hit.Y + .1)
            alongRay = Math.Min((hit.Y - .12) / (eye.Y - hit.Y), .30);
        double x = hit.X + (hit.X - eye.X) * alongRay;
        double z = hit.Z + (hit.Z - eye.Z) * alongRay;
        return x * GameMath.Sin(target.Pos.Yaw) + z * GameMath.Cos(target.Pos.Yaw) < -.30;
    }

    public override void Start(ICoreAPI api)
    {
        api.RegisterMountable(Shoulder.Code, Shoulder.Resolve);
        api.RegisterEntityBehaviorClass("gahandcuffspose", typeof(CaptivePose));
        api.Network.RegisterChannel(Channel).RegisterMessageType<HandRequest>()
            .RegisterMessageType<BindingInput>().RegisterMessageType<BindingMaterials>();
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
        RegisterBindingInput(api, channel);
        void Register(string id, string name, GlKeys key, Action action, bool ctrl = false)
        {
            api.Input.RegisterHotKey(Channel + id, name, key, HotkeyType.CharacterControls, ctrlPressed: ctrl);
            api.Input.SetHotKeyHandler(Channel + id, _ => { action(); return true; });
        }
        void Request(bool untie = false) => channel.SendPacket(new HandRequest {
            TargetId = api.World.Player.CurrentEntitySelection?.Entity?.EntityId ?? 0,
            Untie = untie
        });
        Register("carry", "Shoulder / set down / transfer captive", GlKeys.K, () => Request(false));
        Register("untie", "Untie captive", GlKeys.U, () => Request(true));
        Register("yield", "Surrender / lower hands / struggle", GlKeys.K,
            () => api.SendChatMessage(Status(api.World.Player.Entity) >= State.Bound ? "/struggle" : "/surrender"), ctrl: true);

        api.Input.InWorldAction += (EnumEntityAction action, bool down, ref EnumHandling handling) =>
        {
            var player = api.World.Player?.Entity;
            if (!down || player == null) return;
            if ((Restricted(player) && (action is EnumEntityAction.InWorldLeftMouseDown or EnumEntityAction.InWorldRightMouseDown
                or EnumEntityAction.Sprint or EnumEntityAction.Glide or EnumEntityAction.FloorSit
                || player.MountedOn != null))
                || (FeetBound(player) && action is EnumEntityAction.Forward or EnumEntityAction.Backward
                    or EnumEntityAction.Left or EnumEntityAction.Right or EnumEntityAction.Jump
                    or EnumEntityAction.Up or EnumEntityAction.Down or EnumEntityAction.Sneak
                    or EnumEntityAction.Glide or EnumEntityAction.Sprint or EnumEntityAction.FloorSit))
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
        Cuboidf uprightSelection;
        Cuboidf proneSelection;
        public CaptivePose(Entity entity) : base(entity) { }
        public override string PropertyName() => "gahandcuffspose";

        public override void GetInfoText(StringBuilder text)
        {
            if (entity.Api is not ICoreClientAPI api) return;
            var player = (EntityPlayer)entity;
            string Key(string action) => api.Input.GetHotKeyByCode(Channel + action)?.CurrentMapping.ToString();
            switch (Status(player))
            {
                case State.Surrendered:
                    text.AppendLine("Surrendered · Hold right-click at hands or feet with a binding item");
                    break;
                case State.Bound:
                    text.AppendLine(FeetBound(player) && HandsBound(player) ? "Hands and feet bound"
                        : FeetBound(player) ? "Feet bound · Aim at hands to tie them"
                        : "Hands bound · Aim at feet to tie them");
                    var selected = api.World.Player?.CurrentEntitySelection;
                    var held = api.World.Player?.InventoryManager.ActiveHotbarSlot.Itemstack;
                    if (IsKnife(held) && selected?.Entity == player && selected.HitPosition != null)
                    {
                        bool feetSelected = AimAtFeet(api.World.Player.Entity, player, selected.HitPosition);
                        if (feetSelected ? FeetBound(player) : HandsBound(player))
                            text.AppendLine(feetSelected ? "Right-click to untie feet" : "Right-click to untie hands");
                    }
                    goto case State.Loaded;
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
            var player = (EntityPlayer)entity;
            var state = Status(player);
            bool prone = player.Alive && state == State.Bound && FeetBound(player);
            UpdateSelection(prone, player.Pos.Yaw);
            if (entity.Api is not ICoreClientAPI api) return;
            bool struggling = state >= State.Bound && player.WatchedAttributes.GetLong(EscapeKey) > 0;
            if (player == api.World.Player?.Entity && state != State.Free)
            {
                player.Controls.Sprint = false;
                if (prone || player.MountedOn != null) player.Controls.StopAllMovement();
            }
            // Vanilla interpolation moves passengers through the host's rideable behavior.
            // A shoulder has no such behavior. Keep the remote player's culling bounds
            // at the seat even when a carrier walks far from the pickup point.
            if (player != api.World.Player?.Entity && player.MountedOn?.MountSupplier is Shoulder)
                player.Pos.SetPos(player.MountedOn.SeatPosition);

            elapsed += dt;
            if (elapsed < .1f) return;
            elapsed = 0;
            if (entity.AnimManager?.Animator == null) return;
            if (state != State.Free)
            {
                Pose(player, "headscratch", false);
                Pose(player, "cough", false);
            }
            Pose(player, "gahandsup", state == State.Surrendered);
            Pose(player, "gabound", state == State.Bound && !prone && !struggling);
            Pose(player, "gaprone", prone && !struggling);
            Pose(player, "gagroundstruggle", prone && struggling);
            Pose(player, "gastandstruggle", state == State.Bound && !prone && struggling);
            Pose(player, "gashoulder", state == State.Shouldered && !struggling);
            Pose(player, "gashoulderstruggle", state == State.Shouldered && struggling);
            Pose(player, "gapillion", state == State.Loaded && !struggling);
            Pose(player, "gapillionstruggle", state == State.Loaded && struggling);
            Pose(player, "gabrace", player.WatchedAttributes.GetLong(LoadKey) != 0);
        }

        void UpdateSelection(bool prone, float yaw)
        {
            // Cover the length of the prone player without changing their collision box.
            if (prone)
            {
                if (entity.SelectionBox != proneSelection)
                {
                    uprightSelection = entity.SelectionBox;
                    proneSelection ??= new Cuboidf();
                    entity.SelectionBox = proneSelection;
                }
                float x = .47f + .78f * Math.Abs(GameMath.Sin(yaw));
                float z = .47f + .78f * Math.Abs(GameMath.Cos(yaw));
                proneSelection.Set(-x, 0, -z, x, .43f, z);
            }
            else if (!prone && proneSelection != null)
            {
                if (entity.SelectionBox == proneSelection) entity.SelectionBox = uprightSelection;
                uprightSelection = proneSelection = null;
            }
        }
    }

    static void Pose(EntityPlayer player, string code, bool active)
    {
        SetAnimation(player.AnimManager, code, active);
        if (player.TpAnimManager != player.AnimManager) SetAnimation(player.TpAnimManager, code, active);
    }

    static void SetAnimation(IAnimationManager anim, string code, bool active)
    {
        if (anim?.Animator == null) return;
        if (anim.ActiveAnimationsByAnimCode.ContainsKey(code) == active) return;
        if (active) anim.StartAnimation(code);
        else anim.StopAnimation(code);
    }
}
