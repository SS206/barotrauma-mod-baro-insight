using Barotrauma;
using Barotrauma.Plugins;

namespace BaroInsight;

internal static class Settings
{
    private static BooleanSetting? enabled;
    private static BooleanSetting? health;
    public static bool Health => Enabled && (health?.Value ?? true);
    private static BooleanSetting? modding;
    private static BooleanSetting? deduplicate;

    public static bool Enabled => enabled?.Value ?? true;
    public static bool Modding => modding?.Value ?? false;
    public static bool Deduplicate => deduplicate?.Value ?? true;

    // 原版只在物品状况或情境键变化时才重建提示，设置项改了不会自动生效，这里记录上一次的取值供每帧比对。
    public static (bool Enabled, bool Modding, bool Deduplicate) Snapshot()
        => (Enabled, Modding, Deduplicate);

    public static void Clear()
    {
        enabled = null;
        health = null;
        modding = null;
        deduplicate = null;
    }

    public static void Register(ISettingsService? service)
    {
        if (service == null) { return; }

        enabled = Create("iteminfo.enabled", true, "setting.enabled");
        health = Create("iteminfo.health", true, "setting.health");
        modding = Create("iteminfo.modding", false, "setting.modding");
        deduplicate = Create("iteminfo.deduplicate", true, "setting.deduplicate");

        service.RegisterSetting(enabled);
        service.RegisterSetting(health);
        service.RegisterSetting(modding);
        service.RegisterSetting(deduplicate);
    }

    private static BooleanSetting Create(string identifier, bool defaultValue, string labelTag)
    {
        string? tooltip = Data.Localization.Optional(labelTag + ".tooltip");
        return new BooleanSetting(identifier.ToIdentifier(), defaultValue, Data.Localization.Text(labelTag, identifier))
        {
            ToolTip = tooltip is null ? null : (LocalizedString)tooltip,
            SyncMode = SettingSyncMode.NoSync,
            // 默认 false，不显式打开的话设置页会整条跳过，用户看不到任何开关。
            ShowInUI = true
        };
    }
}
