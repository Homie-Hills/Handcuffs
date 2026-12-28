using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace GawdAwful.Handcuffs;

public sealed class BindingConfig
{
    public double BindHoldSeconds { get; set; } = 3;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public Dictionary<string, double> EscapeSecondsByItem { get; set; } = new()
    {
        ["game:rope"] = 30,
        ["game:flaxtwine"] = 15
    };

    internal static BindingConfig Load(ICoreServerAPI api)
    {
        const string file = "gahandcuffs.json";
        try
        {
            var existing = api.LoadModConfig<BindingConfig>(file);
            if (existing?.EscapeSecondsByItem != null)
            {
                if (!double.IsFinite(existing.BindHoldSeconds) || existing.BindHoldSeconds < .25 || existing.BindHoldSeconds > 60)
                {
                    api.Logger.Warning("[Handcuffs] BindHoldSeconds must be between 0.25 and 60. Using 3 seconds.");
                    existing.BindHoldSeconds = 3;
                }
                return existing;
            }
            var defaults = new BindingConfig();
            if (existing == null) api.StoreModConfig(defaults, file);
            return defaults;
        }
        catch (Exception error)
        {
            api.Logger.Warning("[Handcuffs] Could not read {0}. Using default binding times. {1}", file, error.Message);
            return new BindingConfig();
        }
    }

    internal long Duration(ItemStack stack)
    {
        if (stack?.Collectible is not Item item ||
            !EscapeSecondsByItem.TryGetValue(item.Code.ToString(), out var seconds) ||
            !double.IsFinite(seconds) || seconds < 1 || seconds > 86400) return 0;
        return (long)Math.Round(seconds * 1000);
    }
}
