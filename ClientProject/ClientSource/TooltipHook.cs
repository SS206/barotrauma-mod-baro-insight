using System;
using Barotrauma;
using BaroInsight.Data;

namespace BaroInsight;

internal static class TooltipHook
{
    private static bool reportedFailure;

    public static void Handle(ref LocalizedString existingTooltip, Item item, System.Collections.Generic.IEnumerable<Item> itemsInSlot, Character character)
    {
        // 钩子抛异常会中断原版提示绘制，因此这里必须吞掉一切并只报告一次。
        try
        {
            if (!Settings.Enabled || item?.Prefab == null) { return; }

            ItemDescriptor? descriptor = DescriptorCache.Get(item, Settings.Modding);
            if (descriptor == null || descriptor.IsEmpty) { return; }

            bool showShift = PlayerInput.KeyDown(InputType.ContextualCommand);
            existingTooltip = TooltipRenderer.Append(
                existingTooltip, descriptor, Settings.Deduplicate, showShift, Settings.Modding);
        }
        catch (Exception e)
        {
            if (reportedFailure) { return; }
            reportedFailure = true;
            Commands.ReportError(e);
        }
    }
}
