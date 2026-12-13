using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using static ItemInsight.Data.ValueFormatter;

namespace ItemInsight.Data;

/// <summary>识别已加载的 TSMWeaponAttachment 配置。独立评估预览条件，避免读入持有者的实际状态。</summary>
internal sealed class TsmAttachmentProvider : IRuntimeStatProvider
{
    private readonly Dictionary<ItemPrefab, Rule[]> cache = new();

    internal sealed record Rule(string Key, bool? Crouching, int CanRun, bool SelectedEmpty, float MinCondition,
        Identifier[] Required, int Slot, Dictionary<StatTypes, float> Stats, string[] Extras, float SpreadScale);

    public void Clear() => cache.Clear();

    private Rule[] Rules(ItemPrefab prefab)
    {
        if (!cache.TryGetValue(prefab, out var rules))
        {
            var config = DescriptorBuilder.ResolveConfigElement(prefab);
            cache[prefab] = rules = config == null ? Array.Empty<Rule>() : Parse(config);
        }
        return rules;
    }

    internal static Rule[] Parse(ContentXElement config)
    {
        var rules = new List<Rule>();
        foreach (var node in config.GetChildElements("Holdable")
            .SelectMany(h => h.GetChildElements("TSMWeaponAttachment")).SelectMany(a => a.GetChildElements("Rule")))
        {
            string key = node.GetAttributeString("key", "");
            if (string.IsNullOrWhiteSpace(key)) { continue; }
            var stats = new Dictionary<StatTypes, float>();
            var extras = new List<string>();
            foreach (var stat in node.GetChildElements("Stat"))
            {
                float value = stat.GetAttributeFloat("value", 0);
                if (Enum.TryParse(stat.GetAttributeString("type", ""), true, out StatTypes type) && float.IsFinite(value))
                {
                    stats[type] = value;
                }
            }
            foreach (var resistance in node.GetChildElements("Resistance"))
            {
                string id = resistance.GetAttributeString("type", "");
                if (id.Length == 0) { continue; }
                extras.Add(AfflictionEffectExtractor.T("resistance") + NestSeparator + Localization.Affliction(id.ToIdentifier())
                    + " " + RuntimeItemReader.SignedPercent(resistance.GetAttributeFloat("value", 0)));
            }
            if (node.GetAttributeBool("stabilize", false)) { extras.Add(Localization.Text("runtime.stable")); }
            float thermal = node.GetAttributeFloat("thermalrange", 0);
            if (thermal > 0) { extras.Add(Localization.Text("runtime.thermal") + " " + Number(thermal)); }
            float zoom = node.GetAttributeFloat("zoomfactor", 0);
            if (zoom > 0) { extras.Add(Localization.Text("runtime.zoom") + " " + Number(zoom)); }
            float cap = node.GetAttributeFloat("zoomcap", 0);
            if (cap > 0) { extras.Add(Localization.Text("runtime.zoomcap") + " " + Number(cap)); }
            if (node.GetAttributeString("crosshair", "").Length > 0 || node.GetAttributeString("crosshairpointer", "").Length > 0)
            {
                extras.Add(Localization.Text("runtime.crosshair"));
            }
            bool? crouching = bool.TryParse(node.GetAttributeString("crouching", ""), out bool crouch) ? crouch : null;
            rules.Add(new Rule(key, crouching, node.GetAttributeInt("canrun", -1), node.GetAttributeBool("selectedempty", false),
                node.GetAttributeFloat("mincondition", -1), node.GetAttributeIdentifierArray("required", Array.Empty<Identifier>()),
                node.GetAttributeInt("requiredslot", -1), stats, extras.ToArray(), node.GetAttributeFloat("pelletspread", 0)));
        }
        return rules.ToArray();
    }

    public void Collect(RuntimeItemContext context, RuntimeModifiers modifiers)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        void ReadSource(Item source, Rule[] rules)
        {
            if (rules.Length == 0) { return; }
            string name = Localization.Item(source.Prefab.Identifier);
            foreach (var rule in rules)
            {
                string origin = name;
                if (rule.Required.Length > 0)
                {
                    Item? match = FindRequiredItem(source, rule);
                    if (match == null) { continue; }
                    origin += NestSeparator + Localization.Item(match.Prefab.Identifier);
                }
                Accumulate(rule, origin, source.ConditionPercentage, active, modifiers);
            }
        }
        ReadSource(context.Item, Rules(context.Item.Prefab));
        foreach (var child in context.ActiveChildren)
        {
            ReadSource(child, Rules(child.Prefab));
        }
    }

    private static Item? FindRequiredItem(Item source, Rule rule)
    {
        bool Matches(Item? item) => item != null && !item.Removed &&
            rule.Required.Any(id => item.Prefab.Identifier == id || item.HasTag(id));

        foreach (var container in source.GetComponents<ItemContainer>())
        {
            if (rule.Slot < 0)
            {
                foreach (var child in container.Inventory.AllItems)
                {
                    if (Matches(child)) { return child; }
                }
            }
            else if (rule.Slot < container.Inventory.Capacity)
            {
                var child = container.Inventory.GetItemAt(rule.Slot);
                if (Matches(child)) { return child; }
            }
        }
        return null;
    }

    internal static void Accumulate(Rule rule, string source, float condition, HashSet<string> active, RuntimeModifiers result)
    {
        bool applies = rule.Crouching != true && (rule.CanRun < 0 || rule.CanRun == 1) &&
            (rule.MinCondition < 0 || condition > rule.MinCondition);
        if (applies && !active.Add(rule.Key)) { return; }

        var conditions = new List<string>();
        if (rule.Crouching.HasValue) { conditions.Add(Localization.Text(rule.Crouching.Value ? "runtime.crouch" : "runtime.stand")); }
        if (rule.CanRun >= 0) { conditions.Add(Localization.Text(rule.CanRun == 1 ? "runtime.run" : "runtime.norun")); }
        if (rule.SelectedEmpty) { conditions.Add(Localization.Text("runtime.idle")); }
        if (rule.MinCondition >= 0) { conditions.Add(Localization.Text("runtime.condition") + " > " + Number(rule.MinCondition) + "%"); }
        string label = source + Note(JoinList(conditions));

        var main = new List<string>();
        var extra = new List<string>(rule.Extras);
        foreach (var (type, value) in rule.Stats)
        {
            string amount = type == StatTypes.WeaponsSkillBonus ? Signed(value) : RuntimeItemReader.SignedPercent(value);
            string part = AfflictionEffectExtractor.T(type.ToString()) + " " + amount;
            switch (type)
            {
                case StatTypes.RangedAttackSpeed:
                    if (applies) { result.Speed += value; }
                    break;
                case StatTypes.RangedSpreadReduction:
                    if (applies) { result.SpreadReduction += value; }
                    break;
                case StatTypes.AttackMultiplier:
                    if (applies) { result.Damage += value; }
                    break;
                default:
                    extra.Add(part);
                    continue;
            }
            main.Add(part);
        }
        if (rule.SpreadScale > 0)
        {
            if (applies) { result.SpreadScale = Math.Clamp(result.SpreadScale * rule.SpreadScale, 0.05f, 1f); }
            main.Add(Localization.Field("spread") + " " + Ratio(rule.SpreadScale));
        }

        if (applies)
        {
            result.Sources.AddIfNotEmpty(label, JoinList(main));
            result.Extra.AddIfNotEmpty(label, JoinList(extra));
        }
        else
        {
            result.Conditions.AddIfNotEmpty(label, JoinList(main.Concat(extra)));
        }
    }
}
