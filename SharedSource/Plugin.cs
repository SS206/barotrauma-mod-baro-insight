using Barotrauma;
using Barotrauma.Plugins;

namespace BaroInsight;

public sealed class Plugin : IBarotraumaPlugin
{
    private IDebugConsole? console;
    private ISimpleHookService? hooks;

    public void Init()
    {
        console = PluginServiceProvider.GetService<IDebugConsole>();
        hooks = PluginServiceProvider.GetService<ISimpleHookService>();
        ISettingsService? settings = PluginServiceProvider.GetService<ISettingsService>();

        Settings.Register(settings);
        Commands.Register(console);

        hooks?.RegisterHook<PluginItemSlotGetTooltipDelegate>(TooltipHook.Handle);
        hooks?.RegisterHook<PluginOnPostUpdateDelegate>(TooltipRefresh.Poll);
        hooks?.RegisterHook<PluginOnPostUpdateDelegate>(HealthTooltips.Poll);
        hooks?.RegisterHook<PluginOnPostUpdateDelegate>(OnPostUpdate);
        hooks?.RegisterHook<PluginOnPostUpdateDelegate>(FabricatorTooltips.Poll);
        console?.NewMessage("[BaroInsight] Loaded (v1.0.0)", Microsoft.Xna.Framework.Color.Lime);
    }

    // 商店列表不走槽位提示，只能在主循环里按悬停按需补全。
    private static void OnPostUpdate(float deltaTime) => StoreTooltips.Poll();

    public void OnContentLoaded() => InvalidateContent();

    internal static void InvalidateContent()
    {
        ClearCaches();
        StoreTooltips.InvalidateContent();
        FabricatorTooltips.Invalidate();
    }

    private static void ClearCaches()
    {
        HealthTooltips.Reset();
        Data.AfflictionEffectExtractor.Clear();
        // 反向索引是按原型缓存的，换模组后原型会重建，缓存必须一起清掉。
        Data.DeconstructSourceCache.Clear();
        Data.ProjectileResolver.Clear();
        Data.AmmoBox.Clear();
        Data.TreatmentLookup.Clear();
        Data.Localization.Clear();
        Data.DescriptorCache.Clear();
        Data.TooltipRenderer.ClearCache();
        // 启用状态是按内容包判定的，换模组后必须重算。
        Data.NeurotraumaProfile.Clear();
    }

    public void Dispose()
    {
        hooks?.DeregisterHook<PluginItemSlotGetTooltipDelegate>(TooltipHook.Handle);
        hooks?.DeregisterHook<PluginOnPostUpdateDelegate>(TooltipRefresh.Poll);
        hooks?.DeregisterHook<PluginOnPostUpdateDelegate>(HealthTooltips.Poll);
        hooks?.DeregisterHook<PluginOnPostUpdateDelegate>(OnPostUpdate);
        hooks?.DeregisterHook<PluginOnPostUpdateDelegate>(FabricatorTooltips.Poll);
        Commands.Deregister(console);
        Settings.Clear();
        ClearCaches();

        // 卸载时释放所有弱引用表与会话状态，不触碰已失效 GUI。
        StoreTooltips.Reset();
        FabricatorTooltips.Reset();

        // 已经算好的提示留在槽位上，必须让它重建一次才会回到原版内容。
        TooltipRefresh.InvalidateCurrentSlot();
        TooltipRefresh.Reset();

        hooks = null;
        console = null;
    }
}
