using System.Collections.Generic;
using System.Linq;
using Barotrauma;
using Barotrauma.Items.Components;

namespace ItemInsight.Data;

/// <summary>
/// 模组信息段落：列出组件序列化属性和按触发方式整理的状态效果摘要，供作者排查 XML，普通玩家不需要。
/// </summary>
internal static class ModdingExtractor
{
    public static void ExtractComponent(ItemComponent component, ItemDescriptor descriptor)
    {
        if (component.SerializableProperties == null) { return; }

        InfoSection details = descriptor.GetOrAddSection(
            Localization.Section("details"), SectionPriority.Modding, SectionGate.Modding);

        string owner = Localization.Component(component.Name);
        foreach (KeyValuePair<Identifier, SerializableProperty> pair in component.SerializableProperties.OrderBy(p => p.Key.Value))
        {
            Serialize? attribute = pair.Value.GetAttribute<Serialize>();
            if (attribute == null) { continue; }

            // GetValue 取不到值时返回装箱 false（不是 null），也不抛异常，只能靠类型不符把它筛掉。
            object value = pair.Value.GetValue(component);
            if (value == null) { continue; }
            if (value is bool && pair.Value.PropertyType != typeof(bool)) { continue; }

            string label = owner + ValueFormatter.NestSeparator + Localization.Property(component.Name, pair.Value.Name, attribute.Description);
            details.Add(label, ValueFormatter.Value(value));
        }
    }

    public static void ExtractStatusEffects(ItemComponent component, ItemDescriptor descriptor)
    {
        InfoSection details = descriptor.GetOrAddSection(
            Localization.Section("details"), SectionPriority.Modding, SectionGate.Modding);

        foreach (StatusEffect effect in component.GetAllStatusEffects())
        {
            string branch = Localization.Text("action." + effect.Type.ToString().ToLowerInvariant(), effect.Type.ToString());
            string label = Localization.Component(component.Name) + ValueFormatter.NestSeparator + branch;

            var parts = new List<string>();
            foreach (Affliction affliction in effect.Afflictions)
            {
                if (affliction?.Prefab == null) { continue; }
                parts.Add(Localization.Affliction(affliction.Prefab.Identifier) + " " + ValueFormatter.Signed(affliction.Strength));
            }
            foreach ((Identifier id, float amount) in effect.ReduceAffliction)
            {
                parts.Add(Localization.Affliction(id) + " -" + ValueFormatter.Number(amount));
            }
            foreach ((Identifier propertyName, object value) in effect.PropertyEffects)
            {
                parts.Add(propertyName.Value + "=" + ValueFormatter.Value(value));
            }

            string targets = effect.TargetTypes == StatusEffect.TargetType.Undefined
                ? string.Empty
                : " -> " + string.Join(", ", System.Enum.GetValues<StatusEffect.TargetType>()
                    .Where(t => t != StatusEffect.TargetType.Undefined && effect.TargetTypes.HasFlag(t))
                    .Select(t => t.ToString()));

            details.AddIfNotEmpty(label, string.Join(ValueFormatter.ListSeparator, parts) + targets);
        }
    }
}
