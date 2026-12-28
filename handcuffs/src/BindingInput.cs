using System;
using System.Collections.Generic;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace GawdAwful.Handcuffs;

[ProtoContract]
public sealed class BindingMaterials
{
    [ProtoMember(1)] public string[] Codes { get; set; }
    [ProtoMember(2)] public int HoldMilliseconds { get; set; }
}

public enum BindingAction { Start, Hold, Cancel, Knife }

[ProtoContract]
public sealed class BindingInput
{
    [ProtoMember(1)] public BindingAction Action { get; set; }
    [ProtoMember(2)] public long TargetId { get; set; }
    [ProtoMember(3)] public double X { get; set; }
    [ProtoMember(4)] public double Y { get; set; }
    [ProtoMember(5)] public double Z { get; set; }
}

public sealed partial class Handcuffs
{
    const int HoldTimeoutMs = 650;
    readonly Dictionary<long, PendingBinding> pendingBindings = new();
    BindingRing bindingRing;
    sealed class PendingBinding
    {
        public EntityPlayer Target;
        public bool Feet;
        public ItemSlot Slot;
        public ItemStack Stack;
        public long FinishAt, LastInput;
    }

    static bool IsKnife(ItemStack stack) => stack?.Collectible.Tool == EnumTool.Knife;
    int HoldMilliseconds => (int)Math.Round(config.BindHoldSeconds * 1000);

    void RegisterBindingInput(ICoreClientAPI api, IClientNetworkChannel channel)
    {
        var materials = new HashSet<string>(StringComparer.Ordinal);
        int holdMilliseconds = 3000;
        channel.SetMessageHandler<BindingMaterials>(packet =>
        {
            materials.Clear();
            foreach (var code in packet.Codes ?? Array.Empty<string>()) materials.Add(code);
            if (packet.HoldMilliseconds > 0) holdMilliseconds = packet.HoldMilliseconds;
        });
        EntityPlayer target = null;
        ItemSlot startedSlot = null;
        ItemStack startedStack = null;
        bool feet = false;
        long startedAt = 0;

        bool CanAimToBind(EntityPlayer actor, EntityPlayer captive, ItemStack stack, Vec3d hit, bool aimFeet)
        {
            return stack != null && stack.Attributes.GetInt("clothId") == 0 && materials.Contains(stack.Collectible.Code.ToString()) &&
                Status(captive) is State.Surrendered or State.Bound &&
                !(aimFeet ? FeetBound(captive) : HandsBound(captive)) &&
                actor.Pos.XYZ.Add(actor.LocalEyePos).DistanceTo(captive.Pos.XYZ.Add(hit)) <= 3.5;
        }

        double? RingProgress()
        {
            if (!api.Input.MouseGrabbed || api.HideGuis || api.IsGamePaused) return null;
            var player = api.World.Player;
            var selection = player?.CurrentEntitySelection;
            if (!MayBind(player?.Entity) || player.WorldData.CurrentGameMode == EnumGameMode.Spectator ||
                selection?.Entity is not EntityPlayer captive || selection.HitPosition == null ||
                captive.MountedOn != null) return null;
            var slot = player.InventoryManager.ActiveHotbarSlot;
            bool aimFeet = AimAtFeet(player.Entity, captive, selection.HitPosition);
            if (!CanAimToBind(player.Entity, captive, slot.Itemstack, selection.HitPosition, aimFeet)) return null;
            if (target != captive || aimFeet != feet || slot != startedSlot || slot.Itemstack != startedStack) return 0;
            return Math.Clamp((Environment.TickCount64 - startedAt) / (double)holdMilliseconds, 0, 1);
        }

        bindingRing = new BindingRing(api, RingProgress);
        api.Event.RegisterRenderer(bindingRing, EnumRenderStage.Ortho, Channel + ".binding");

        void Send(BindingAction action, EntitySelection selection = null) =>
            channel.SendPacket(new BindingInput
            {
                Action = action, TargetId = selection?.Entity.EntityId ?? 0,
                X = selection?.HitPosition.X ?? 0, Y = selection?.HitPosition.Y ?? 0, Z = selection?.HitPosition.Z ?? 0
            });

        void Cancel()
        {
            if (target == null) return;
            target = null;
            startedSlot = null;
            startedStack = null;
            Send(BindingAction.Cancel);
        }

        api.Event.MouseDown += mouse =>
        {
            if (mouse.Handled || mouse.Button != EnumMouseButton.Right || !api.Input.MouseGrabbed) return;
            var player = api.World.Player;
            var selection = player?.CurrentEntitySelection;
            if (selection?.Entity is not EntityPlayer captive || selection.HitPosition == null ||
                captive == player.Entity || !MayBind(player.Entity) || captive.MountedOn != null) return;
            var slot = player.InventoryManager.ActiveHotbarSlot;
            var stack = slot.Itemstack;
            if (stack == null) return;
            bool aimFeet = AimAtFeet(player.Entity, captive, selection.HitPosition);
            if (IsKnife(stack) && Status(captive) == State.Bound && (aimFeet ? FeetBound(captive) : HandsBound(captive)))
            {
                Send(BindingAction.Knife, selection);
                mouse.Handled = true;
                return;
            }
            if (!materials.Contains(stack.Collectible.Code.ToString())) return;
            mouse.Handled = true;
            if (!CanAimToBind(player.Entity, captive, stack, selection.HitPosition, aimFeet)) return;
            target = captive;
            feet = aimFeet;
            startedSlot = slot;
            startedStack = stack;
            startedAt = Environment.TickCount64;
            Send(BindingAction.Start, selection);
        };
        api.Event.MouseUp += mouse =>
        {
            if (mouse.Button == EnumMouseButton.Right) Cancel();
        };
        api.Event.RegisterGameTickListener(_ =>
        {
            if (target == null) return;
            var player = api.World.Player;
            var selection = player?.CurrentEntitySelection;
            if (!api.Input.MouseGrabbed || !api.Input.MouseButton.Right || api.IsGamePaused ||
                !MayBind(player?.Entity) || selection?.Entity != target || selection.HitPosition == null ||
                AimAtFeet(player.Entity, target, selection.HitPosition) != feet ||
                player.InventoryManager.ActiveHotbarSlot != startedSlot || startedSlot.Itemstack != startedStack ||
                (feet ? FeetBound(target) : HandsBound(target)))
            {
                Cancel();
                return;
            }
            Send(BindingAction.Hold, selection);
        }, 100);
    }

    static bool MayBind(EntityPlayer actor) => actor != null && actor.Alive && !Restricted(actor) &&
        !FeetBound(actor) && actor.MountedOn == null && actor.WatchedAttributes.GetLong(LoadKey) == 0;

    void HandleBindingInput(IServerPlayer player, BindingInput input)
    {
        var actor = player.Entity;
        if (actor == null) return;
        long id = actor.EntityId;
        if (input.Action == BindingAction.Cancel)
        {
            pendingBindings.Remove(id);
            return;
        }
        var other = server.World.GetEntityById(input.TargetId) as EntityPlayer;
        var hit = new Vec3d(input.X, input.Y, input.Z);
        if (player.WorldData.CurrentGameMode == EnumGameMode.Spectator || !MayBind(actor) ||
            other == null || other.MountedOn != null || !ValidHit(other, hit) || !Reach(actor, other, hit))
        {
            pendingBindings.Remove(id);
            return;
        }
        var slot = player.InventoryManager.ActiveHotbarSlot;
        var stack = slot.Itemstack;
        bool feet = AimAtFeet(actor, other, hit);
        bindings.TryGetValue(other.EntityId, out var binding);
        if (input.Action == BindingAction.Knife)
        {
            pendingBindings.Remove(id);
            if (binding != null && IsKnife(stack)) UnbindLimb(binding, actor, feet);
            return;
        }
        if (config.Duration(stack) == 0 || stack.Attributes.GetInt("clothId") != 0 ||
            (binding == null && Status(other) != State.Surrendered) ||
            (feet ? binding?.Feet : binding?.Hands) != null)
        {
            pendingBindings.Remove(id);
            return;
        }
        if (input.Action == BindingAction.Start)
        {
            pendingBindings[id] = new PendingBinding
            {
                Target = other, Feet = feet, Slot = slot, Stack = stack,
                FinishAt = Now + HoldMilliseconds, LastInput = Now
            };
            return;
        }
        if (input.Action != BindingAction.Hold || !pendingBindings.TryGetValue(id, out var pending)) return;
        if (Now - pending.LastInput > HoldTimeoutMs || pending.Target != other ||
            pending.Feet != feet || pending.Slot != slot || pending.Stack != stack)
        {
            pendingBindings.Remove(id);
            return;
        }
        pending.LastInput = Now;
        if (Now < pending.FinishAt) return;
        pendingBindings.Remove(id);
        FinishBinding(actor, other, slot, feet, binding);
    }

    static bool ValidHit(EntityPlayer target, Vec3d hit)
    {
        var box = target.SelectionBox;
        const double tolerance = .08;
        return hit.X >= box.X1-tolerance && hit.X <= box.X2+tolerance &&
            hit.Y >= box.Y1-tolerance && hit.Y <= box.Y2+tolerance &&
            hit.Z >= box.Z1-tolerance && hit.Z <= box.Z2+tolerance;
    }

    void UnbindLimb(Binding binding, EntityPlayer actor, bool feet)
    {
        var item = feet ? binding.Feet : binding.Hands;
        if (item == null) return;
        if ((feet ? binding.Hands : binding.Feet) == null)
        {
            Release(binding, actor);
            return;
        }
        if (feet)
        {
            binding.Feet = null;
            binding.FeetBinder = null;
            binding.GroundAnchor = null;
        }
        else
        {
            binding.Hands = null;
            binding.Binder = null;
        }
        binding.Captive.WatchedAttributes.RemoveAttribute(feet ? FeetKey : HandsKey);
        if (binding.EscapeAt > Now + EscapeDuration(binding))
        {
            binding.EscapeAt = Now + EscapeDuration(binding);
            binding.Captive.WatchedAttributes.SetLong(EscapeKey, binding.EscapeAt);
        }
        ReturnBinding(item, binding.Captive, actor);
        Tell(actor, feet ? "Feet untied." : "Hands untied.");
        Tell(binding.Captive, feet ? "Your feet are free." : "Your hands are free.");
    }
}
