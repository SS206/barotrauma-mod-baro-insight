using System;
using System.Collections.Generic;
using Barotrauma;

namespace BaroInsight.Data;

/// <summary>
/// 弹药箱并不真的装几百发子弹，而是每次使用扣一点耐久并生成一发，耐久归零即视为用尽。
/// 因此「单发耐久消耗」能换算成总发数，也正是玩家真正关心的那个数字。
/// </summary>
internal static class AmmoBox
{
    // 单发成本只取决于原型配置，可以按原型缓存；总发数还要乘上实例耐久，不能缓存。
    private static readonly Dictionary<ItemPrefab, Info?> cache = new Dictionary<ItemPrefab, Info?>();

    public sealed class Info
    {
        /// <summary>箱子吐出来的那个物品，正常情况下就是弹丸本身。</summary>
        public ItemPrefab Ammo { get; }

        public float CostPerShot { get; }

        public Info(ItemPrefab ammo, float costPerShot)
        {
            Ammo = ammo;
            CostPerShot = costPerShot;
        }
    }

    public static void Clear() => cache.Clear();

    /// <summary>不是弹药箱时返回 null。总发数按实例耐久上限换算，品质或模组改了上限才跟得上。</summary>
    public static Info? Describe(Item? item)
    {
        Info? info = Describe(item?.Prefab);
        return info;
    }

    public static Info? Describe(ItemPrefab? prefab)
    {
        if (prefab == null) { return null; }
        if (cache.TryGetValue(prefab, out Info? cached)) { return cached; }

        Info? info = Build(prefab);
        cache[prefab] = info;
        return info;
    }

    public static bool IsAmmoBox(Item? item) => Describe(item?.Prefab) != null;

    public static bool IsAmmoBox(ItemPrefab? prefab) => Describe(prefab) != null;

    public static int ShotCount(Item? item)
    {
        Info? info = Describe(item);
        if (info == null) { return 0; }

        int shots = (int)MathF.Round((item?.MaxCondition ?? 100f) / info.CostPerShot);
        return shots > 1 ? shots : 0;
    }

    /// <summary>无实例时（商店/制作台列表）按原型默认耐久上限估算弹药箱总发数。</summary>
    public static int ShotCount(ItemPrefab? prefab)
    {
        Info? info = Describe(prefab);
        if (info == null || prefab == null) { return 0; }

        ContentXElement? config = DescriptorBuilder.ResolveConfigElement(prefab);
        float maxCondition = config != null
            ? config.GetAttributeFloat("maxcondition", config.GetAttributeFloat("health", 100f))
            : 100f;
        if (maxCondition <= 0f) { maxCondition = 100f; }

        int shots = (int)MathF.Round(maxCondition / info.CostPerShot);
        return shots > 1 ? shots : 0;
    }

    private static Info? Build(ItemPrefab prefab)
    {
        ContentXElement? config = DescriptorBuilder.ResolveConfigElement(prefab);
        if (config == null) { return null; }

        foreach (ContentXElement container in config.GetChildElements("ItemContainer"))
        {
            float cost = ConditionCost(container);
            if (cost <= 0f) { continue; }

            // 只有真能吐出一发弹丸的才算弹药箱；孵化器、武器掉落箱、电池仓同样用「消耗耐久生成物品」，
            // 但吐出来的不是弹药，不能按弹药量显示。
            foreach (ItemPrefab spawned in SpawnTargets(container))
            {
                if (ProjectileResolver.For(spawned) == null) { continue; }
                return new Info(spawned, cost);
            }
        }

        return null;
    }

    private static IEnumerable<ItemPrefab> SpawnTargets(ContentXElement container)
    {
        foreach (ContentXElement effect in container.GetChildElements("StatusEffect"))
        {
            string type = effect.GetAttributeString("type", string.Empty);
            if (string.Equals(type, "OnBroken", StringComparison.OrdinalIgnoreCase)) { continue; }

            foreach (ContentXElement spawn in effect.GetChildElements("SpawnItem"))
            {
                Identifier[] ids = spawn.GetAttributeIdentifierArray("identifiers", Array.Empty<Identifier>());
                if (ids.Length == 0) { ids = spawn.GetAttributeIdentifierArray("identifier", Array.Empty<Identifier>()); }

                foreach (Identifier id in ids)
                {
                    if (ItemPrefab.Prefabs.TryGet(id, out ItemPrefab? target) && target != null) { yield return target; }
                }
            }
        }
    }

    /// <summary>每次使用消耗的耐久；同一次使用可能由多个状态效果各扣一点，需要累加。</summary>
    private static float ConditionCost(ContentXElement containerElement)
    {
        float cost = 0f;
        foreach (ContentXElement effect in containerElement.GetChildElements("StatusEffect"))
        {
            string type = effect.GetAttributeString("type", string.Empty);
            if (string.Equals(type, "OnBroken", StringComparison.OrdinalIgnoreCase)) { continue; }

            string target = effect.GetAttributeString("target", effect.GetAttributeString("targettype", string.Empty));
            if (!target.Contains("this", StringComparison.OrdinalIgnoreCase)) { continue; }

            float condition = effect.GetAttributeFloat("condition", 0f);
            if (condition < 0f) { cost += -condition; }
        }
        return cost;
    }
}
