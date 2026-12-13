using Barotrauma;
using Barotrauma.Items.Components;

namespace ItemInsight.Data;

internal static class DescriptorBuilder
{
    // 不做缓存：组件属性、需求项和状态效果覆盖都能被潜艇/装配文件里的实例 XML 改写
    // （ItemComponent.Load 在 usePrefabValues=false 时会逐个覆盖属性），按原型建键会串用不同实例的数据。
    public static ItemDescriptor? Build(Item? item, bool modding, RuntimeItemSnapshot? snapshot = null)
    {
        if (item?.Prefab == null) { return null; }

        var descriptor = new ItemDescriptor();
        (snapshot ?? RuntimeItemReader.Capture(item))?.Append(item.Prefab, descriptor);
        // 脚本效果排在最前：这类物品的 XML 效果本来就是空的，先写能让它出现在「效果」段首行。
        NeurotraumaExtractor.Extract(item.Prefab, descriptor);
        ItemLevelExtractor.Extract(item, descriptor, modding);

        foreach (ItemComponent component in item.Components)
        {
            ComponentExtractor.Extract(component, descriptor);

            // 投射物通过 inheritstatuseffectsfrom 复制了近战组件的整份效果列表，
            // 逐个组件再跑一遍只会重复同一段内容；InfoSection 内部会按整行去重，这里照跑即可。
            EffectsExtractor.Extract(component, descriptor);

            if (modding)
            {
                ModdingExtractor.ExtractComponent(component, descriptor);
                ModdingExtractor.ExtractStatusEffects(component, descriptor);
            }
        }

        return descriptor;
    }

    /// <summary>
    /// 只看原型、不看实例的版本，供商店、制作台列表这类「有 ItemPrefab 但没有 Item」的界面使用。
    /// 组件与状态效果读不到实例对象，因此退回到解析原型 XML。
    /// </summary>
    public static ItemDescriptor? BuildForPrefab(ItemPrefab? prefab, bool modding, bool includeWearableDefense = false)
    {
        if (prefab == null) { return null; }

        var descriptor = new ItemDescriptor();
        NeurotraumaExtractor.Extract(prefab, descriptor);
        ItemLevelExtractor.ExtractFromPrefab(prefab, descriptor, modding);

        ContentXElement? config = ResolveConfigElement(prefab);
        if (config != null)
        {
            ComponentExtractor.ExtractFromElement(prefab, config, descriptor, includeWearableDefense);
            EffectsExtractor.ExtractFromElement(prefab, config, descriptor);
        }

        return descriptor;
    }

    /// <summary>防御性回退：变体原型若自身 ConfigElement 为空，则顺着 VariantOf 查找父原型配置。</summary>
    internal static ContentXElement? ResolveConfigElement(ItemPrefab? prefab)
    {
        if (prefab == null) { return null; }
        if (prefab.ConfigElement != null) { return prefab.ConfigElement; }

        ItemPrefab? current = prefab;
        for (int depth = 0; depth < 4 && current != null && !current.VariantOf.IsEmpty; depth++)
        {
            if (!ItemPrefab.Prefabs.TryGet(current.VariantOf, out ItemPrefab? parent) || parent == null)
            {
                break;
            }
            if (parent.ConfigElement != null) { return parent.ConfigElement; }
            current = parent;
        }

        return null;
    }
}
