using System;
using Barotrauma;
using ItemInsight.Data;

namespace ItemInsight;

internal static class TooltipRefresh
{
    private const float HoverPollInterval = 0.2f;

    private static bool initialized;
    private static bool reportedFailure;
    private static (bool Enabled, bool Modding, bool Deduplicate) lastSeen;
    private static LanguageIdentifier lastLanguage;
    private static int lastLanguageVersion;

    private static float hoverElapsed;
    private static ushort lastHoveredItemId;
    private static int lastHoveredFingerprint;

    public static void Poll(float deltaTime)
    {
        try
        {
            (bool Enabled, bool Modding, bool Deduplicate) current = Settings.Snapshot();
            LanguageIdentifier currentLanguage = GameSettings.CurrentConfig.Language;
            int languageVersion = TextManager.LanguageVersion;

            if (!initialized)
            {
                initialized = true;
                lastSeen = current;
                lastLanguage = currentLanguage;
                lastLanguageVersion = languageVersion;
                return;
            }

            bool languageChanged = currentLanguage != lastLanguage || languageVersion != lastLanguageVersion;
            if (languageChanged)
            {
                lastLanguage = currentLanguage;
                lastLanguageVersion = languageVersion;
                // 运行期切换语言不会触发 OnContentLoaded，统一在此清理本地化缓存并通知商店/制作台失效。
                Localization.Clear();
                DescriptorCache.Clear();
                TooltipRenderer.ClearCache();
                StoreTooltips.InvalidateContent();
                FabricatorTooltips.Invalidate();
            }

            if (languageChanged || current != lastSeen)
            {
                lastSeen = current;
                InvalidateCurrentSlot();
                return;
            }

            if (!current.Enabled) { return; }

            // 仅对当前鼠标悬停的单个槽位做 0.2s 节流检测：子物品或运行时属性变化时触发原版重建提示。
            hoverElapsed += deltaTime;
            if (hoverElapsed < HoverPollInterval) { return; }
            hoverElapsed = 0f;

            if (Inventory.SelectedSlot is not { } slot)
            {
                lastHoveredItemId = 0;
                return;
            }

            Item? hovered = slot.ParentInventory?.GetItemAt(slot.SlotIndex);
            if (hovered == null || hovered.Removed)
            {
                lastHoveredItemId = 0;
                return;
            }

            int fingerprint = DescriptorCache.ComputeFingerprint(hovered);
            if (hovered.ID != lastHoveredItemId)
            {
                lastHoveredItemId = hovered.ID;
                lastHoveredFingerprint = fingerprint;
                return;
            }

            if (fingerprint != lastHoveredFingerprint)
            {
                lastHoveredFingerprint = fingerprint;
                slot.ForceTooltipRefresh = true;
            }
        }
        catch (Exception e)
        {
            if (reportedFailure) { return; }
            reportedFailure = true;
            Commands.ReportError(e);
        }
    }

    // 原版 TooltipNeedsRefresh 只看状况百分比和情境键，插件改不动那个判断，
    // 但可以置 ForceTooltipRefresh 让它下一帧重建。
    public static void InvalidateCurrentSlot()
    {
        if (Inventory.SelectedSlot is { } slot)
        {
            slot.ForceTooltipRefresh = true;
        }
    }

    public static void Reset()
    {
        initialized = false;
        reportedFailure = false;
        lastSeen = default;
        lastLanguage = default;
        lastLanguageVersion = 0;
        hoverElapsed = 0f;
        lastHoveredItemId = 0;
        lastHoveredFingerprint = 0;
    }
}
