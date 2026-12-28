using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace GawdAwful.Handcuffs;

sealed class BindingRing(ICoreClientAPI api, Func<double?> progress) : IRenderer
{
    const int Steps = 48;
    const int TextureSize = 56;
    readonly int[] textures = new int[Steps + 1];
    public double RenderOrder => 0.95;
    public int RenderRange => 1;

    public void OnRenderFrame(float dt, EnumRenderStage stage)
    {
        var fraction = progress();
        if (!fraction.HasValue) return;
        int step = (int)Math.Floor(fraction.Value * Steps);
        if (textures[step] == 0) textures[step] = DrawRing(step);
        float size = 38 * Math.Clamp(RuntimeEnv.GUIScale, .75f, 1.75f);
        api.Render.Render2DTexturePremultipliedAlpha(textures[step],
            (api.Render.FrameWidth - size) / 2, (api.Render.FrameHeight - size) / 2, size, size, 100);
    }

    int DrawRing(int step)
    {
        using var surface = new ImageSurface(Format.Argb32, TextureSize, TextureSize);
        using var pen = new Context(surface);
        const double radius = 22, center = TextureSize / 2d, top = -Math.PI / 2;
        pen.Arc(center, center, radius, top, top + Math.Tau);
        pen.LineWidth = 5;
        pen.SetSourceRGBA(.06, .05, .04, .78);
        pen.StrokePreserve();
        pen.LineWidth = 2.25;
        pen.SetSourceRGBA(.92, .89, .8, .55);
        pen.Stroke();
        if (step != 0)
        {
            pen.Arc(center, center, radius, top, top + Math.Tau * step / Steps);
            pen.LineWidth = 3.5;
            pen.LineCap = LineCap.Round;
            pen.SetSourceRGBA(1, .77, .35, 1);
            pen.Stroke();
        }
        return api.Gui.LoadCairoTexture(surface, true);
    }

    public void Dispose()
    {
        api.Event.UnregisterRenderer(this, EnumRenderStage.Ortho);
        foreach (int texture in textures)
            if (texture != 0) api.Gui.DeleteTexture(texture);
        Array.Clear(textures);
    }
}
