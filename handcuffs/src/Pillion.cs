using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace GawdAwful.Handcuffs;

public sealed partial class Handcuffs
{
    Harmony pillionRenderer;

    void AttachPillionRenderer()
    {
        // The game's Rider2 point is on Midsection. The actual leather pad is on
        // Rear, which pitches independently. Only adjust the captive's draw matrix.
        pillionRenderer = new Harmony(Channel + ".pillion");
        pillionRenderer.Patch(AccessTools.Method(typeof(EntityPlayerShapeRenderer),
            nameof(EntityPlayerShapeRenderer.loadModelMatrixForPlayer)),
            postfix: new HarmonyMethod(typeof(Handcuffs), nameof(AlignPillion)));
    }

    public override void Dispose()
    {
        bindingRing?.Dispose();
        bindingRing = null;
        pillionRenderer?.UnpatchAll(pillionRenderer.Id);
        pillionRenderer = null;
        damageHook?.UnpatchAll(damageHook.Id);
        damageHook = null;
        base.Dispose();
    }

    static void AlignPillion(EntityPlayerShapeRenderer __instance, Entity entity, bool isSelf, bool isShadowPass)
    {
        if (entity is not EntityPlayer rider ||
            rider.MountedOn is not EntityRideableSeat { CanControl: false, Config.APName: "Rider2" } seat ||
            Status(rider) != State.Loaded || seat.Entity is not Entity elk ||
            !elk.Code.Path.StartsWith("tameddeer-elk-", StringComparison.Ordinal) ||
            elk.Properties.Client.Renderer is not EntityShapeRenderer renderer) return;

        // Leave the separate first-person hands camera alone.
        if (isSelf && !isShadowPass && rider.Api is ICoreClientAPI client &&
            client.Render.CameraType == EnumCameraMode.FirstPerson && !client.Settings.Bool["immersiveFpMode"]) return;

        var pad = elk.AnimManager?.Animator?.GetPosebyName("PillionParent", StringComparison.Ordinal);
        if (pad?.AnimModelMatrix is not { Length: 16 } bone) return;

        // The passenger may be drawn first. Refresh the mount's current transform
        // without advancing step pitch or water bob a second time.
        renderer.loadModelMatrix(elk, 0, isShadowPass: true);
        var model = __instance.ModelMat;
        Mat4f.Mul(model, renderer.ModelMat, bone);
        Mat4f.Translate(model, model, 2.75f / 16, 1f / 16, 3f / 16);
        float scale = rider.Properties.Client.Size / elk.Properties.Client.Size;
        Mat4f.Scale(model, scale, scale, scale);
        Mat4f.Translate(model, model, -.5f, seat.Config.RiderOffset?.Y ?? -.55f, -.5f);
    }
}
