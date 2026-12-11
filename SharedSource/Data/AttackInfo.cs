using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma;

namespace ItemInsight.Data;

public readonly struct AfflictionInfo
{
    public readonly string Label;
    public readonly float Strength;
    public readonly float Probability;
    public readonly bool IsBuff;

    public AfflictionInfo(string label, float strength, float probability, bool isBuff)
    {
        Label = label;
        Strength = strength;
        Probability = probability;
        IsBuff = isBuff;
    }
}

/// <summary>
/// 攻击数据的统一视图。近战/电击类组件是 internal，拿不到 Attack 对象，只能回退到 XML 解析。
/// </summary>
internal sealed class AttackInfo
{
    public List<AfflictionInfo> Afflictions { get; } = new List<AfflictionInfo>();
    public float Penetration { get; private set; }
    public float StructureDamage { get; private set; }
    public float ItemDamage { get; private set; }
    public float Force { get; private set; }
    public float SeverLimbsProbability { get; private set; }
    public float Range { get; private set; }

    public bool HasDamage => Afflictions.Count > 0;

    public static AttackInfo FromAttack(Attack? attack)
    {
        var info = new AttackInfo();
        if (attack == null) { return info; }

        foreach (Affliction affliction in attack.Afflictions.Keys)
        {
            info.AddAffliction(affliction);
        }

        info.Penetration = attack.Penetration;
        info.StructureDamage = attack.StructureDamage;
        info.ItemDamage = attack.ItemDamage;
        info.Force = attack.Force;
        info.SeverLimbsProbability = attack.SeverLimbsProbability;
        info.Range = attack.Range;
        return info;
    }

    /// <summary>
    /// 命中后附加的额外伤害（如步枪爆头加成）写在 Attack 的子 StatusEffect 里，
    /// 不在组件的状态效果列表中，需要单独补上，否则提示会漏掉这部分伤害。
    /// </summary>
    public void AppendNestedStatusEffects(Attack? attack)
    {
        if (attack == null) { return; }
        foreach (StatusEffect effect in attack.StatusEffects)
        {
            foreach (Affliction affliction in effect.Afflictions.Where(a => a?.Prefab != null))
            {
                AddAffliction(affliction);
            }
        }
    }

    public static AttackInfo FromElement(ContentXElement? element)
    {
        var info = new AttackInfo();
        if (element == null) { return info; }

        info.AppendAfflictionElements(element);

        // Attack 内部嵌套的 StatusEffect（如爆头加成、附加燃烧/流血）同样属于命中伤害。
        foreach (ContentXElement effect in element.GetChildElements("StatusEffect"))
        {
            info.AppendAfflictionElements(effect);
            foreach (ContentXElement explosion in effect.GetChildElements("Explosion"))
            {
                info.AppendAfflictionElements(explosion);
            }
        }

        info.Penetration = element.GetAttributeFloat("penetration", 0f);
        info.StructureDamage = element.GetAttributeFloat("structuredamage", 0f);
        info.ItemDamage = element.GetAttributeFloat("itemdamage", 0f);
        // 近战写的是 targetimpulse，远程与爆炸写 targetforce，两者是同一含义的不同属性名。
        info.Force = element.GetAttributeFloat("targetforce", element.GetAttributeFloat("targetimpulse", 0f));
        info.SeverLimbsProbability = element.GetAttributeFloat("severlimbsprobability", 0f);
        info.Range = element.GetAttributeFloat("damagerange", 0f);
        return info;
    }

    /// <summary>
    /// 部分模组弹丸（如龙息弹、燃烧弹、破片弹）不写 Attack 或 Attack 内无直接创伤，
    /// 而是通过 Projectile 下的 OnImpact / OnUse / OnBroken 状态效果或 Explosion 施加伤害，这里作通用回退读取。
    /// </summary>
    public void AppendFromProjectileEffects(ContentXElement? projectileElement)
    {
        if (projectileElement == null) { return; }

        foreach (ContentXElement effect in projectileElement.GetChildElements("StatusEffect"))
        {
            string type = effect.GetAttributeString("type", string.Empty);
            if (!string.Equals(type, "OnImpact", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(type, "OnUse", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(type, "OnBroken", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            AppendAfflictionElements(effect);
            foreach (ContentXElement explosion in effect.GetChildElements("Explosion"))
            {
                AppendAfflictionElements(explosion);
            }
        }
    }

    private void AppendAfflictionElements(ContentXElement parent)
    {
        foreach (ContentXElement child in parent.GetChildElements("Affliction"))
        {
            Identifier id = child.GetAttributeIdentifier("identifier", Identifier.Empty);
            if (id.IsEmpty) { continue; }

            float strength = child.GetAttributeFloat("strength", child.GetAttributeFloat("amount", 0f));
            if (strength <= 0f) { continue; }

            float probability = child.GetAttributeFloat("probability", 1f);
            bool isBuff = AfflictionPrefab.Prefabs.TryGet(id, out AfflictionPrefab? prefab) && prefab != null && prefab.IsBuff;
            Afflictions.Add(new AfflictionInfo(Localization.Affliction(id), strength, probability, isBuff));
        }
    }

    private void AddAffliction(Affliction affliction)
    {
        if (affliction?.Prefab == null) { return; }
        if (affliction.Strength <= 0f) { return; }

        string label = Localization.Affliction(affliction.Prefab.Identifier);
        Afflictions.Add(new AfflictionInfo(label, affliction.Strength, affliction.Probability, affliction.Prefab.IsBuff));
    }

    public void MergeFrom(AttackInfo other)
    {
        if (other == null) { return; }
        Afflictions.AddRange(other.Afflictions);
        Penetration = MathF.Max(Penetration, other.Penetration);
        StructureDamage += other.StructureDamage;
        ItemDamage += other.ItemDamage;
        Force = MathF.Max(Force, other.Force);
        SeverLimbsProbability = MathF.Max(SeverLimbsProbability, other.SeverLimbsProbability);
        Range = MathF.Max(Range, other.Range);
    }

    /// <summary>
    /// 按创伤名称聚合：同概率相加；同一创伤的必中值与额外概率值折叠为「基础 (+额外/概率)」；
    /// 仅有 3 段及以上小概率触发的同类创伤折叠为区间，避免长列表刷屏。
    /// </summary>
    public string DescribeDamage(bool buffs)
    {
        var order = new List<string>();
        var groups = new Dictionary<string, List<(float Strength, float Probability)>>();

        foreach (AfflictionInfo item in Afflictions.Where(a => a.IsBuff == buffs))
        {
            if (!groups.TryGetValue(item.Label, out List<(float Strength, float Probability)>? list))
            {
                list = new List<(float Strength, float Probability)>();
                groups[item.Label] = list;
                order.Add(item.Label);
            }

            int idx = list.FindIndex(e => MathF.Abs(e.Probability - item.Probability) < 0.0001f);
            if (idx >= 0)
            {
                list[idx] = (list[idx].Strength + item.Strength, list[idx].Probability);
            }
            else
            {
                list.Add((item.Strength, item.Probability));
            }
        }

        var parts = new List<string>(order.Count);
        foreach (string label in order)
        {
            parts.Add(DescribeGroup(label, groups[label]));
        }

        return string.Join(ValueFormatter.ListSeparator, parts);
    }

    private static string DescribeGroup(string label, List<(float Strength, float Probability)> entries)
    {
        float baseStrength = 0f;
        var probs = new List<(float Strength, float Probability)>();

        foreach ((float strength, float probability) in entries)
        {
            if (probability <= 0f || probability >= 0.999f)
            {
                baseStrength += strength;
            }
            else
            {
                probs.Add((strength, probability));
            }
        }

        if (baseStrength > 0f && probs.Count == 0)
        {
            return label + " " + ValueFormatter.Number(baseStrength);
        }

        if (baseStrength > 0f)
        {
            string extras = string.Join(", ", probs.Select(p => "+" + ValueFormatter.Number(p.Strength) + "/" + ValueFormatter.Percent(p.Probability)));
            return label + " " + ValueFormatter.Number(baseStrength) + ValueFormatter.Note(extras);
        }

        if (probs.Count == 1)
        {
            return label + " " + ValueFormatter.Number(probs[0].Strength) + ValueFormatter.Note(ValueFormatter.Percent(probs[0].Probability));
        }

        if (probs.Count == 2)
        {
            string pair = string.Join(" / ", probs.Select(p => ValueFormatter.Number(p.Strength) + ValueFormatter.Note(ValueFormatter.Percent(p.Probability))));
            return label + " " + pair;
        }

        float min = probs.Min(p => p.Strength);
        float max = probs.Max(p => p.Strength);
        string range = ValueFormatter.Range(ValueFormatter.Number(min), ValueFormatter.Number(max));
        string rolls = Localization.Format("format.multistage", "[count] rolls", ("count", ValueFormatter.Number(probs.Count)));
        return label + " " + range + ValueFormatter.Note(rolls);
    }
}
