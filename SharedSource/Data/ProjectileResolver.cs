using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma;
using Barotrauma.Items.Components;

namespace ItemInsight.Data;

/// <summary>
/// 实例预览先查询游戏选中的弹丸。静态预览沿容器与生成配置查找弹丸原型。
/// </summary>
internal static class ProjectileResolver
{
    private const int MaxDepth = 5;

    private static readonly Dictionary<(ItemPrefab Prefab, bool Strict), Resolved?> cache
        = new Dictionary<(ItemPrefab, bool), Resolved?>();
    private static readonly Dictionary<ItemPrefab, Resolved?> generated = new();

    /// <summary>该物品最终会打出什么东西：自身是弹丸时返回自身，是弹匣/弹药箱时返回其中装的弹丸。</summary>
    public sealed class Resolved
    {
        public ItemPrefab Prefab { get; }
        public AttackInfo Attack { get; }
        public int HitScanCount { get; }
        public float Spread { get; }

        /// <summary>发射冲量，后坐力的一部分（武器与弹丸相加才是总量）。</summary>
        public float LaunchImpulse { get; }

        /// <summary>hitscan 弹丸的最大射程（像素）；非 hitscan 为 0。</summary>
        public float HitScanMaxRange { get; }

        /// <summary>非 hitscan 弹丸的存活时间，射程由它间接决定。</summary>
        public float DeactivationTime { get; }

        /// <summary>单发散射出的弹丸数量（如霰弹壳通过 SpawnItem 一次生成多枚弹丸）。</summary>
        public int PelletCount { get; }

        public Resolved(ItemPrefab prefab, AttackInfo attack, int hitScanCount, float spread,
            float launchImpulse, float hitScanMaxRange, float deactivationTime, int pelletCount = 1)
        {
            Prefab = prefab;
            Attack = attack;
            HitScanCount = hitScanCount;
            Spread = spread;
            LaunchImpulse = launchImpulse;
            HitScanMaxRange = hitScanMaxRange;
            DeactivationTime = deactivationTime;
            PelletCount = pelletCount > 1 ? pelletCount : 1;
        }

        public Resolved WithPelletCount(int count)
            => count > PelletCount
                ? new Resolved(Prefab, Attack, HitScanCount, Spread, LaunchImpulse, HitScanMaxRange, DeactivationTime, count)
                : this;

        public bool HasData => Attack.HasDamage || Attack.Penetration > 0f || HitScanCount > 1;
    }

    public static void Clear()
    {
        cache.Clear();
        generated.Clear();
        tagIndex = null;
    }

    /// <summary>
    /// strict 为真时只接受「明确指定了某个物品 identifier」的容器声明。像装弹器那样写
    /// items="coilgunammo" 的标签会展开出十来种弹药，取其中一种的伤害当成它的属性就是误导。
    /// </summary>
    public static Resolved? For(ItemPrefab? prefab, bool strict = true)
    {
        if (prefab == null) { return null; }

        (ItemPrefab, bool) key = (prefab, strict);
        if (cache.TryGetValue(key, out Resolved? cached)) { return cached; }

        Resolved? resolved = Resolve(prefab, strict, new HashSet<Identifier>(), 0);
        cache[key] = resolved;
        return resolved;
    }

    /// <summary>采用游戏当前选中的实例。只读查询，不触发容器的 OnUse。</summary>
    public static Resolved? Loaded(RangedWeapon weapon, out bool predicted)
    {
        predicted = true;
        var projectile = weapon.FindProjectile(triggerOnUseOnContainers: false);
        if (projectile?.Item is { Removed: false } item)
        {
            var attack = AttackInfo.FromAttack(projectile.Attack);
            attack.AppendNestedStatusEffects(projectile.Attack);
            if (!attack.HasDamage) { attack.AppendFromProjectileEffects(projectile.originalElement); }
            // 有些容器弹体只在触发时生成子物品，保留其配置中的子弹体信息。
            if (!attack.HasDamage && For(item.Prefab) is { } spawned && spawned.Prefab != item.Prefab)
            {
                return spawned;
            }
            predicted = false;
            return new Resolved(item.Prefab, attack, projectile.HitScanCount, projectile.Spread,
                projectile.LaunchImpulse, projectile.Hitscan ? projectile.HitScanMaxRange : 0,
                projectile.Hitscan ? 0 : projectile.DeactivationTime);
        }

        // 仅使用实际存在的生成式容器。空容器的 Containable 列表只能用于可用类型提示。
        foreach (var child in weapon.Item.ContainedItems)
        {
            if (child == null || child.Removed || child.Condition <= 0 || child.GetComponent<Projectile>() != null) { continue; }
            if (!generated.TryGetValue(child.Prefab, out var prediction))
            {
                generated[child.Prefab] = prediction = ResolveGenerated(child.Prefab);
            }
            if (prediction != null) { return prediction; }
        }
        return null;
    }

    private static Resolved? ResolveGenerated(ItemPrefab container)
    {
        var config = DescriptorBuilder.ResolveConfigElement(container);
        if (config == null) { return null; }
        foreach (var (prefab, count) in ResolveSpawnItems(config))
        {
            if (For(prefab) is { } result) { return result.WithPelletCount(count); }
        }
        return null;
    }

    /// <summary>武器能装哪些弹药（用于空枪时列出可用弹药名称）。</summary>
    public static IEnumerable<ItemPrefab> AcceptedAmmo(ItemPrefab? weapon)
    {
        var seen = new HashSet<Identifier>();
        foreach (ItemPrefab source in AmmoSources(weapon))
        {
            if (source.ConfigElement == null) { continue; }

            foreach (ContentXElement container in source.ConfigElement.GetChildElements("ItemContainer"))
            {
                foreach (ItemPrefab candidate in ResolveContainables(container, strict: false))
                {
                    if (!seen.Add(candidate.Identifier)) { continue; }
                    if (For(candidate) == null) { continue; }
                    yield return candidate;
                }
            }
        }
    }

    /// <summary>
    /// 手持武器自己就有容器；炮塔的弹药放在独立的装弹器里，只能顺着可替换连接件（tag "turretammosource"）找到它。
    /// </summary>
    private static IEnumerable<ItemPrefab> AmmoSources(ItemPrefab? weapon)
    {
        if (weapon == null) { yield break; }

        yield return weapon;

        if (weapon.SwappableItem == null) { yield break; }
        foreach ((Identifier requiredTag, Identifier swapTo) in weapon.SwappableItem.ConnectedItemsToSwap)
        {
            if (requiredTag != "turretammosource" || swapTo.IsEmpty) { continue; }
            if (ItemPrefab.Prefabs.TryGet(swapTo, out ItemPrefab? loader) && loader != null) { yield return loader; }
        }
    }

    private static Resolved? Resolve(ItemPrefab prefab, bool strict, HashSet<Identifier> visited, int depth)
    {
        if (depth > MaxDepth || !visited.Add(prefab.Identifier)) { return null; }

        ContentXElement? config = prefab.ConfigElement;
        if (config == null && !prefab.VariantOf.IsEmpty && ItemPrefab.Prefabs.TryGet(prefab.VariantOf, out ItemPrefab? parent))
        {
            config = parent?.ConfigElement;
        }
        if (config == null) { return null; }

        Resolved? self = FromProjectileElement(prefab, config.GetChildElement("Projectile"));
        if (self != null) { return self; }

        // 1. 优先沿 ItemContainer 的 Containable 声明下钻。
        foreach (ContentXElement container in config.GetChildElements("ItemContainer"))
        {
            foreach (ItemPrefab candidate in ResolveContainables(container, strict))
            {
                Resolved? nested = Resolve(candidate, strict, visited, depth + 1);
                if (nested != null) { return nested; }
            }
        }

        // 2. 通用回退：许多模组弹鼓/弹匣在 Containable 里只写标签（如 shotgunammo），
        //    实际弹药通过 spawnwithid 或 StatusEffect/SpawnItem 生成；SpawnItem / spawnwithid 本身就是精确物品 ID。
        foreach (ContentXElement container in config.GetChildElements("ItemContainer"))
        {
            foreach (ItemPrefab candidate in ResolveSpawnWithIds(container))
            {
                Resolved? nested = Resolve(candidate, strict, visited, depth + 1);
                if (nested != null) { return nested; }
            }
        }

        foreach ((ItemPrefab candidate, int spawnCount) in ResolveSpawnItems(config))
        {
            Resolved? nested = Resolve(candidate, strict, visited, depth + 1);
            if (nested != null)
            {
                // 若当前物品是弹丸/霰弹壳（带 Projectile），一次触发生成多枚子弹丸时记录弹丸数。
                bool isCarrierShell = config.GetChildElement("Projectile") != null;
                return isCarrierShell && spawnCount > 1 ? nested.WithPelletCount(spawnCount) : nested;
            }
        }

        return null;
    }

    private static Resolved? FromProjectileElement(ItemPrefab prefab, ContentXElement? projectileElement)
    {
        if (projectileElement == null) { return null; }

        ContentXElement? attackElement = projectileElement.GetChildElement("Attack");
        AttackInfo attack = AttackInfo.FromElement(attackElement);
        if (!attack.HasDamage)
        {
            attack.AppendFromProjectileEffects(projectileElement);
        }

        var resolved = new Resolved(
            prefab,
            attack,
            projectileElement.GetAttributeInt("hitscancount", 1),
            projectileElement.GetAttributeFloat("spread", 0f),
            projectileElement.GetAttributeFloat("launchimpulse", 0f),
            projectileElement.GetAttributeFloat("hitscanmaxrange", 0f),
            projectileElement.GetAttributeFloat("deactivationtime", 0f));

        return resolved.HasData ? resolved : null;
    }

    private static IEnumerable<ItemPrefab> ResolveSpawnWithIds(ContentXElement container)
    {
        Identifier[] ids = container.GetAttributeIdentifierArray("spawnwithid", Array.Empty<Identifier>());
        var seen = new HashSet<Identifier>();
        foreach (Identifier id in ids)
        {
            if (id.IsEmpty || !seen.Add(id)) { continue; }
            if (ItemPrefab.Prefabs.TryGet(id, out ItemPrefab? target) && target != null)
            {
                yield return target;
            }
        }
    }

    private static IEnumerable<(ItemPrefab Prefab, int Count)> ResolveSpawnItems(ContentXElement config)
    {
        var hosts = new List<(ContentXElement Element, bool IsProjectile)>();
        foreach (ContentXElement container in config.GetChildElements("ItemContainer"))
        {
            hosts.Add((container, false));
        }
        foreach (ContentXElement projectile in config.GetChildElements("Projectile"))
        {
            hosts.Add((projectile, true));
        }

        var seen = new HashSet<Identifier>();
        foreach ((ContentXElement host, bool isProjectile) in hosts)
        {
            foreach (ContentXElement effect in host.GetChildElements("StatusEffect"))
            {
                string type = effect.GetAttributeString("type", string.Empty);
                bool allowed = isProjectile
                    ? string.Equals(type, "OnUse", StringComparison.OrdinalIgnoreCase)
                      || string.Equals(type, "OnImpact", StringComparison.OrdinalIgnoreCase)
                      || string.Equals(type, "OnBroken", StringComparison.OrdinalIgnoreCase)
                    : string.Equals(type, "OnUse", StringComparison.OrdinalIgnoreCase)
                      || string.Equals(type, "OnSecondaryUse", StringComparison.OrdinalIgnoreCase);
                if (!allowed) { continue; }

                var perEffectCounts = new Dictionary<Identifier, int>();
                var order = new List<Identifier>();

                foreach (ContentXElement spawn in effect.GetChildElements("SpawnItem"))
                {
                    Identifier[] ids = spawn.GetAttributeIdentifierArray("identifiers", Array.Empty<Identifier>());
                    if (ids.Length == 0) { ids = spawn.GetAttributeIdentifierArray("identifier", Array.Empty<Identifier>()); }
                    int count = Math.Max(1, spawn.GetAttributeInt("count", spawn.GetAttributeInt("amount", 1)));

                    foreach (Identifier id in ids)
                    {
                        if (id.IsEmpty) { continue; }
                        if (!perEffectCounts.ContainsKey(id))
                        {
                            perEffectCounts[id] = 0;
                            order.Add(id);
                        }
                        perEffectCounts[id] += count;
                    }
                }

                foreach (Identifier id in order)
                {
                    if (!seen.Add(id)) { continue; }
                    if (ItemPrefab.Prefabs.TryGet(id, out ItemPrefab? target) && target != null)
                    {
                        yield return (target, perEffectCounts[id]);
                    }
                }
            }
        }
    }

    private static IEnumerable<ItemPrefab> ResolveContainables(ContentXElement container, bool strict)
    {
        foreach (ContentXElement containable in container.GetChildElements("Containable"))
        {
            Identifier[] ids = containable.GetAttributeIdentifierArray("items", Array.Empty<Identifier>());
            if (ids.Length == 0) { ids = containable.GetAttributeIdentifierArray("item", Array.Empty<Identifier>()); }

            foreach (Identifier id in ids)
            {
                foreach (ItemPrefab match in Match(id, strict))
                {
                    yield return match;
                }
            }
        }
    }

    // 声明里既可能是 identifier，也可能是 tag（如 coilgunammo），两种都要能命中。
    private static IEnumerable<ItemPrefab> Match(Identifier idOrTag, bool strict)
    {
        if (ItemPrefab.Prefabs.TryGet(idOrTag, out ItemPrefab? direct) && direct != null)
        {
            yield return direct;
            yield break;
        }

        if (strict) { yield break; }

        foreach (ItemPrefab prefab in ByTag(idOrTag)) { yield return prefab; }
    }

    // 按标签反向查要遍历全部原型，提示是每帧可能重建的，所以建一次索引复用。
    private static Dictionary<Identifier, List<ItemPrefab>>? tagIndex;

    private static List<ItemPrefab> ByTag(Identifier tag)
    {
        if (tagIndex == null)
        {
            tagIndex = new Dictionary<Identifier, List<ItemPrefab>>();
            foreach (ItemPrefab prefab in ItemPrefab.Prefabs)
            {
                if (prefab?.Tags == null) { continue; }
                foreach (Identifier prefabTag in prefab.Tags)
                {
                    if (!tagIndex.TryGetValue(prefabTag, out List<ItemPrefab>? list))
                    {
                        list = new List<ItemPrefab>();
                        tagIndex[prefabTag] = list;
                    }
                    list.Add(prefab);
                }
            }
        }

        return tagIndex.TryGetValue(tag, out List<ItemPrefab>? matches) ? matches : EmptyList;
    }

    private static readonly List<ItemPrefab> EmptyList = new List<ItemPrefab>();
}
