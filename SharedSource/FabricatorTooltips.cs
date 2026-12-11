using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Barotrauma;
using ItemInsight.Data;

namespace ItemInsight;

/// <summary>
/// 制作台（原版制作台、医疗制作台及所有 XML/C# 模组制作台）配方列表的按需悬停提示增强。
/// 利用 GameMain.Update 中 GUI.Update -> PluginOnPostUpdateDelegate -> GUI.Draw 的同帧顺序，
/// 仅在鼠标悬停于配方条目（或其内部子控件）时以 O(1) 代价更新当前控件的 ToolTip。
/// </summary>
internal static class FabricatorTooltips
{
    /// <summary>
    /// 写入某控件 ToolTip 时的完整快照。
    /// Original 为该控件被修改前的原始提示（关闭开关时精确还原）；
    /// Base 为用于去重与拼接的原版基准文本（子控件自身无提示时继承所在配方行的原版文本）；
    /// Full 为写入后的整串内容，用于识别原版 SetRecipeTooltip 是否已覆写。
    /// </summary>
    private sealed class Applied
    {
        public string Original { get; }
        public string Base { get; }
        public string Full { get; }
        public bool Modding { get; }
        public bool Deduplicate { get; }
        public bool ShowShift { get; }
        public int Revision { get; }

        public Applied(
            string original,
            string baseText,
            string fullText,
            bool modding,
            bool deduplicate,
            bool showShift,
            int revision)
        {
            Original = original;
            Base = baseText;
            Full = fullText;
            Modding = modding;
            Deduplicate = deduplicate;
            ShowShift = showShift;
            Revision = revision;
        }

        public bool Matches(
            string current,
            string expectedBase,
            bool modding,
            bool deduplicate,
            bool showShift,
            int currentRevision)
            => Full == current
               && Base == expectedBase
               && Modding == modding
               && Deduplicate == deduplicate
               && ShowShift == showShift
               && Revision == currentRevision;
    }

    // 限制沿 Parent 向上查找配方行的最大层数，覆盖 FabricationLimitReachedText 等子控件并避免深层遍历。
    private const int MaxParentDepth = 6;

    // 弱引用键确保制作台销毁或 UI 重建后旧 GUIComponent 可立即被 GC 回收，不造成内存泄漏。
    private static readonly ConditionalWeakTable<GUIComponent, Applied> applied
        = new ConditionalWeakTable<GUIComponent, Applied>();

    private static bool hasTrackedEntries;
    private static WeakReference<GameSession>? lastSession;
    private static bool wasSessionRunning;
    private static int revision;
    private static bool reportedFailure;

    public static void Poll(float deltaTime)
    {
        // 钩子异常会中断主循环，必须全量捕获且仅上报一次。
        try
        {
            TrackSession();

            if (!Settings.Enabled)
            {
                Revert();
                return;
            }

            GUIComponent? hovered = GUI.MouseOn;
            if (hovered == null) { return; }

            (GUIComponent Frame, FabricationRecipe Recipe)? resolved = ResolveRecipe(hovered);
            if (resolved == null) { return; }

            Apply(hovered, resolved.Value.Frame, resolved.Value.Recipe);
        }
        catch (Exception e)
        {
            if (reportedFailure) { return; }
            reportedFailure = true;
            Commands.ReportError(e);
        }
    }

    /// <summary>内容包重载或语言切换后递增版本号，使已记录的配方提示在下次悬停时基于最新原型重建。</summary>
    public static void Invalidate()
    {
        unchecked { revision++; }
    }

    /// <summary>插件卸载时清理全部静态状态与弱引用表；不触碰 GUI，卸载阶段组件可能已失效。</summary>
    public static void Reset()
    {
        ClearTracked();
        lastSession = null;
        wasSessionRunning = false;
        revision = 0;
        reportedFailure = false;
    }

    private static void TrackSession()
    {
        GameSession? session = GameMain.GameSession;
        bool isRunning = session?.IsRunning ?? false;

        GameSession? previousSession = null;
        bool hadSession = lastSession != null;
        lastSession?.TryGetTarget(out previousSession);

        bool sessionChanged = !ReferenceEquals(session, previousSession) || (hadSession && session == null);
        bool roundEnded = wasSessionRunning && !isRunning;

        if (sessionChanged || roundEnded)
        {
            ClearTracked();
            lastSession = session != null ? new WeakReference<GameSession>(session) : null;
        }
        wasSessionRunning = isRunning;
    }

    private static (GUIComponent Frame, FabricationRecipe Recipe)? ResolveRecipe(GUIComponent hovered)
    {
        GUIComponent? current = hovered;
        for (int depth = 0; depth <= MaxParentDepth && current != null; depth++)
        {
            // Fabricator.CreateRecipes 创建的行容器为 GUIFrame 且 UserData = FabricationRecipe；
            // 限定 GUIFrame 可排除 activateButton 等可能携带 FabricationRecipe 的 GUIButton。
            if (current is GUIFrame && current.UserData is FabricationRecipe recipe)
            {
                return (current, recipe);
            }
            current = current.Parent;
        }
        return null;
    }

    private static void Apply(GUIComponent target, GUIComponent recipeFrame, FabricationRecipe recipe)
    {
        // 不劫持行内由模组添加的自定义交互按钮的独立提示。
        if (target != recipeFrame && target is GUIButton) { return; }

        string current = target.ToolTip?.NestedStr?.Value ?? string.Empty;
        bool modding = Settings.Modding;
        bool deduplicate = Settings.Deduplicate;
        bool showShift = PlayerInput.KeyDown(InputType.ContextualCommand);

        bool hadRecord = applied.TryGetValue(target, out Applied? last);
        bool stillOurs = hadRecord && last != null && last.Full == current;

        string original = stillOurs ? last!.Original : current;

        // 悬停在子控件（如 FabricationLimitReachedText）且其自身无原版提示时，
        // 继承配方行最新的原版提示作为基准（包含蓝图解锁/未解锁状态）。
        string baseText = (target != recipeFrame && string.IsNullOrWhiteSpace(original))
            ? GetVanillaBase(recipeFrame)
            : original;

        if (stillOurs && last!.Matches(current, baseText, modding, deduplicate, showShift, revision))
        {
            return;
        }

        if (!ItemPrefab.Prefabs.TryGet(recipe.TargetItemPrefabIdentifier, out ItemPrefab? prefab) || prefab == null)
        {
            if (stillOurs)
            {
                target.ToolTip = RichString.Rich(original);
                applied.Remove(target);
            }
            return;
        }

        ItemDescriptor? descriptor = DescriptorCache.GetForPrefab(prefab, modding, includeWearableDefense: true);
        string? combined = BuildCombined(baseText, descriptor, deduplicate, showShift, modding);
        if (combined == null)
        {
            if (stillOurs)
            {
                target.ToolTip = RichString.Rich(original);
                applied.Remove(target);
            }
            return;
        }

        target.ToolTip = RichString.Rich(combined);
        string written = target.ToolTip?.NestedStr?.Value ?? combined;
        applied.AddOrUpdate(target, new Applied(original, baseText, written, modding, deduplicate, showShift, revision));
        hasTrackedEntries = true;
    }

    private static string GetVanillaBase(GUIComponent frame)
    {
        string current = frame.ToolTip?.NestedStr?.Value ?? string.Empty;
        if (applied.TryGetValue(frame, out Applied? last) && last.Full == current)
        {
            return last.Base;
        }
        return current;
    }

    private static string? BuildCombined(
        string baseText,
        ItemDescriptor? descriptor,
        bool deduplicate,
        bool showShift,
        bool modding)
    {
        if (descriptor == null || descriptor.IsEmpty) { return null; }

        bool hasBase = !string.IsNullOrWhiteSpace(baseText);
        // 传入真实原版文本作为 existing 以支持逐行去重；
        // 原版描述为空时传空串，再剥离 TooltipRenderer.Append 产生的多余前导换行。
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

    /// <summary>关闭 iteminfo.enabled 时立即还原尚未被原版覆写的控件提示。</summary>
    private static void Revert()
    {
        if (!hasTrackedEntries) { return; }

        foreach (KeyValuePair<GUIComponent, Applied> pair in (IEnumerable<KeyValuePair<GUIComponent, Applied>>)applied)
        {
            GUIComponent component = pair.Key;
            Applied entry = pair.Value;
            if (component.Parent == null) { continue; }
            if (component.ToolTip?.NestedStr?.Value != entry.Full) { continue; }
            component.ToolTip = RichString.Rich(entry.Original);
        }

        ClearTracked();
    }

    private static void ClearTracked()
    {
        if (!hasTrackedEntries) { return; }
        applied.Clear();
        hasTrackedEntries = false;
    }
}
