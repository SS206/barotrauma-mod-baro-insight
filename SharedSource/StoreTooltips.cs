using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Barotrauma;
using ItemInsight.Data;

namespace ItemInsight;

/// <summary>
/// 商店买/卖列表用的是 ItemPrefab 而不是 Item 实例，走不到槽位提示钩子，
/// 利用 GameMain.Update 中 GUI.Update -> PluginOnPostUpdateDelegate -> GUI.Draw 的同帧顺序，
/// 仅在商店面板打开且鼠标悬停于商品行（GUIFrame）时以 O(1) 代价写入 ToolTip。
/// </summary>
internal static class StoreTooltips
{
    /// <summary>写进某个行提示的那一次记录。Base 是追加前的原版内容，Full 是追加后的整串。</summary>
    private sealed class Applied
    {
        public string Base { get; }
        public string Full { get; }
        public bool Modding { get; }
        public bool Deduplicate { get; }
        public bool ShowShift { get; }
        public int Revision { get; }

        public Applied(
            string baseText,
            string fullText,
            bool modding,
            bool deduplicate,
            bool showShift,
            int revision)
        {
            Base = baseText;
            Full = fullText;
            Modding = modding;
            Deduplicate = deduplicate;
            ShowShift = showShift;
            Revision = revision;
        }

        /// <summary>整串内容、开关、情境键与内容/语言版本都没变，这一行不需要再动。</summary>
        public bool Matches(
            string current,
            bool modding,
            bool deduplicate,
            bool showShift,
            int currentRevision)
            => Full == current
               && Modding == modding
               && Deduplicate == deduplicate
               && ShowShift == showShift
               && Revision == currentRevision;
    }

    // 弱引用键确保商店行销毁或重建后可立即被 GC 回收，不造成跨回合内存泄漏。
    private static readonly ConditionalWeakTable<GUIComponent, Applied> applied
        = new ConditionalWeakTable<GUIComponent, Applied>();

    private static bool hasTrackedEntries;
    private static WeakReference<GUIComponent>? lastContainer;
    private static int revision;
    private static bool reportedFailure;

    public static void InvalidateContent()
    {
        unchecked { revision++; }
    }

    public static void Poll()
    {
        try
        {
            CampaignUI? ui = GameMain.GameSession?.Campaign?.CampaignUI;
            GUIComponent? container = ui?.GetTabContainer(CampaignMode.InteractionType.Store);

            GUIComponent? previousContainer = null;
            bool hadContainer = lastContainer != null;
            lastContainer?.TryGetTarget(out previousContainer);

            // 离开哨站/跨回合新建 CampaignUI 或退回主菜单时，旧商店容器已被替换或销毁，立即清空记录。
            // 同一哨站内仅仅关闭面板时 container 仍是同一实例，这里不清表，避免再次打开重复追加。
            if (container == null || !ReferenceEquals(container, previousContainer))
            {
                if (hadContainer || hasTrackedEntries) { ClearTracked(); }
                lastContainer = container != null ? new WeakReference<GUIComponent>(container) : null;
            }

            if (!Settings.Enabled)
            {
                Revert();
                return;
            }

            // 不能看目标组件自身的 Visible：商店页的内容帧是 Store.CreateUI 自己建的，
            // SelectTab 只切换外层 tab 的可见性，父子之间没有任何联动，写在那儿判断恒为真。
            // 真正的开关是「战役界面是否显示」加上「当前选中页是不是商店」。
            if (ui == null || container == null || !ui.Campaign.ShowCampaignUI || ui.SelectedTab != CampaignMode.InteractionType.Store)
            {
                return;
            }

            // 仅检查当前悬停控件：Store.CreateItemFrame 的商品行是 GUIFrame，
            // 既消除每帧全子树遍历，也排除购物车内同样携带 PurchasedItem 的 GUINumberInput。
            if (GUI.MouseOn is not GUIFrame hovered) { return; }
            if (hovered.UserData is not PurchasedItem purchased || purchased.ItemPrefab == null) { return; }
            if (!IsDescendantOf(hovered, container)) { return; }

            ApplyToHovered(hovered, purchased.ItemPrefab);
        }
        catch (Exception e)
        {
            if (reportedFailure) { return; }
            reportedFailure = true;
            Commands.ReportError(e);
        }
    }

    private static void ApplyToHovered(GUIFrame row, ItemPrefab prefab)
    {
        bool modding = Settings.Modding;
        bool deduplicate = Settings.Deduplicate;
        bool showShift = PlayerInput.KeyDown(InputType.ContextualCommand);

        string current = row.ToolTip?.NestedStr?.Value ?? string.Empty;

        bool hadRecord = applied.TryGetValue(row, out Applied? last);
        bool stillOurs = hadRecord && last != null && last.Full == current;

        if (stillOurs && last!.Matches(current, modding, deduplicate, showShift, revision))
        {
            return;
        }

        // 内容仍是上次写入的整串，说明只是开关、Shift 或内容/语言版本变化：回退到原版 Base 重拼。
        string baseText = stillOurs ? last!.Base : current;

        string? combined = Render(baseText, prefab, modding, deduplicate, showShift);
        if (combined == null)
        {
            if (stillOurs)
            {
                row.ToolTip = RichString.Rich(baseText);
                applied.Remove(row);
            }
            return;
        }

        row.ToolTip = RichString.Rich(combined);
        string written = row.ToolTip?.NestedStr?.Value ?? combined;
        applied.AddOrUpdate(row, new Applied(baseText, written, modding, deduplicate, showShift, revision));
        hasTrackedEntries = true;
    }

    private static string? Render(string baseText, ItemPrefab prefab, bool modding, bool deduplicate, bool showShift)
    {
        ItemDescriptor? descriptor = DescriptorCache.GetForPrefab(prefab, modding, includeWearableDefense: false);
        if (descriptor == null || descriptor.IsEmpty) { return null; }

        bool hasBase = !string.IsNullOrWhiteSpace(baseText);
        // 传入真实原版文本作为 existing，使 iteminfo.deduplicate 真实生效；
        // 原版文本为空时剥离 TooltipRenderer.Append 产生的多余前导换行。
        LocalizedString existing = hasBase ? (LocalizedString)baseText : (LocalizedString)string.Empty;
        LocalizedString appended = TooltipRenderer.Append(existing, descriptor, deduplicate, showShift, modding);
        string combined = appended.Value;

        if (!hasBase)
        {
            combined = combined.TrimStart('\n');
            return string.IsNullOrEmpty(combined) ? null : combined;
        }

        return combined == baseText ? null : combined;
    }

    private static bool IsDescendantOf(GUIComponent component, GUIComponent ancestor)
    {
        for (GUIComponent? current = component.Parent; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor)) { return true; }
        }
        return false;
    }

    /// <summary>关闭开关时把追加内容撤回去，不让它留在界面上。</summary>
    private static void Revert()
    {
        if (!hasTrackedEntries) { return; }

        foreach (KeyValuePair<GUIComponent, Applied> pair in (IEnumerable<KeyValuePair<GUIComponent, Applied>>)applied)
        {
            GUIComponent child = pair.Key;
            Applied entry = pair.Value;
            if (child.Parent == null) { continue; }
            // 原版已经重写过这一行（例如数量或拥有量变了），此时还原反而会盖掉新内容。
            if (child.ToolTip?.NestedStr?.Value != entry.Full) { continue; }
            child.ToolTip = RichString.Rich(entry.Base);
        }

        ClearTracked();
    }

    private static void ClearTracked()
    {
        if (!hasTrackedEntries) { return; }
        applied.Clear();
        hasTrackedEntries = false;
    }

    // 卸载时调用：清理弱引用表与静态状态，不碰已失效 GUI。
    public static void Reset()
    {
        ClearTracked();
        lastContainer = null;
        revision = 0;
        reportedFailure = false;
    }
}
