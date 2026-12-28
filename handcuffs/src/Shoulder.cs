using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace GawdAwful.Handcuffs;

// A transient passenger seat, never registered as a normal rideable behavior on a player.
sealed class Shoulder : IMountable
{
    public const string Code = "gahandcuffs-shoulder";
    public Entity OnEntity { get; }
    public IMountableSeat[] Seats { get; }
    public EntityPos Position => OnEntity.Pos;
    public double StepPitch => 0;
    public Entity Controller => OnEntity;
    public EntityControls ControllingControls => null;
    public bool AnyMounted() => Seats[0].Passenger != null;

    public Shoulder(EntityPlayer carrier)
    {
        OnEntity = carrier;
        Seats = new IMountableSeat[] { new Seat(this) };
    }

    public static IMountableSeat Resolve(IWorldAccessor world, TreeAttribute data)
    {
        if (world.Side != EnumAppSide.Client) return null; // no stale mounts on world load
        return world.GetEntityById(data.GetLong("entityIdMount")) is EntityPlayer carrier
            ? new Shoulder(carrier).Seats[0] : null;
    }

    sealed class Seat : EntitySeat
    {
        const float Forward = .19f, Right = .36f, Height = .68f;
        readonly EntityPos pos = new();
        readonly Matrixf transform = new();
        public Seat(Shoulder carrier) : base(carrier, Code, new SeatConfig { BodyYawLimit = 0 })
        {
            // Mounted inputs go to the seat itself, bypassing the player's InWorldAction hook.
            controls.OnAction = (EnumEntityAction action, bool down, ref EnumHandling handling) =>
            {
                if (down) handling = EnumHandling.PreventSubsequent;
            };
        }
        public override Vec3f LocalEyePos => eyePos.Set(-.75f * GameMath.Sin(Entity.Pos.Yaw),
            .57f, -.75f * GameMath.Cos(Entity.Pos.Yaw));
        public override Entity Entity => MountSupplier.OnEntity;
        public override EnumMountAngleMode AngleMode => EnumMountAngleMode.FixateYaw;
        public override float FpHandPitchFollow => 0;
        // Attach the visible passenger in torso space. Keep camera interpolation and
        // animated bob out of SeatPosition, which also drives server-side physics.
        public override Matrixf RenderTransform
        {
            get
            {
                transform.Identity();
                if (Entity is not EntityPlayer carrier || carrier.Api is not ICoreClientAPI api ||
                    api.World.Player?.Entity is not EntityPlayer viewer ||
                    carrier.Properties.Client.Renderer is not EntityShapeRenderer renderer)
                    return transform;

                var torso = carrier.TpAnimManager?.Animator?.GetPosebyName("UpperTorso", System.StringComparison.Ordinal);
                if (torso?.AnimModelMatrix == null || torso.ForElement?.inverseModelTransform == null)
                    return transform;

                // The renderer already translated a remote rider to the seat. A local
                // player is drawn at the camera origin, interpolated between physics ticks.
                var seat = SeatPosition;
                var host = carrier.Pos;
                var camera = viewer.CameraPos;
                if (viewer == carrier)
                    transform.Translate(camera.X-seat.X, camera.Y-seat.InternalY, camera.Z-seat.Z);
                else if (viewer == Passenger)
                    transform.Translate(host.X-camera.X, host.InternalY-camera.Y, host.Z-camera.Z);
                else
                    transform.Translate(host.X-seat.X, host.InternalY-seat.InternalY, host.Z-seat.Z);

                var yaw = viewer == carrier && api.Render.CameraType == EnumCameraMode.FirstPerson
                    ? carrier.BodyYaw : renderer.bodyYawLerped;
                float size = carrier.Properties.Client.Size;
                // Apply the same bone deformation used by equipped meshes, then undo
                // the yaw the player renderer adds after the seat transform.
                return transform.RotateX(host.Roll).RotateY(yaw + GameMath.PIHALF)
                    .RotateZ(carrier.WalkPitch).RotateX(renderer.nowSwivelRad)
                    .Scale(size, size, size).Translate(-.5f, 0, -.5f)
                    .Mul(torso.AnimModelMatrix).Mul(torso.ForElement.inverseModelTransform)
                    .Translate(.5f-Forward, Height, .5f-Right)
                    .Scale(1/size, 1/size, 1/size)
                    .RotateY(-host.Yaw - GameMath.PIHALF);
            }
        }
        public override AnimationMetaData SuggestedAnimation => null;
        public override EntityPos SeatPosition
        {
            get
            {
                // Place the hips ahead of the right shoulder so the stomach rests on it.
                var sin = GameMath.Sin(Entity.Pos.Yaw);
                var cos = GameMath.Cos(Entity.Pos.Yaw);
                pos.SetFrom(Entity.Pos).Add(Forward * sin - Right * cos, Height, Forward * cos + Right * sin);
                pos.Pitch = pos.Roll = 0;
                return pos;
            }
        }
        public override void MountableToTreeAttributes(TreeAttribute tree)
        {
            base.MountableToTreeAttributes(tree);
            tree.SetString("className", Code);
            tree.SetLong("entityIdMount", Entity.EntityId);
        }
    }
}
