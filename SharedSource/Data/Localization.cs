using System;
using System.Collections.Generic;
using System.Text;
using Barotrauma;

namespace BaroInsight.Data;

internal static class Localization
{
    private const string Prefix = "iteminfo.";

    /// <summary>
    /// 剥离 Barotrauma 富文本标记（如 ‖color:...‖、‖color:end‖、‖end‖），保留纯文本正文。
    /// 若出现未配对的孤立 ‖，仅跳过该符号而不吞掉后续文本。
    /// </summary>
    public static string StripRichText(string? text)
    {
        if (string.IsNullOrEmpty(text)) { return string.Empty; }
        if (text.IndexOf('‖') < 0) { return text; }

        var builder = new StringBuilder(text.Length);
        int cursor = 0;
        while (cursor < text.Length)
        {
            int open = text.IndexOf('‖', cursor);
            if (open < 0)
            {
                builder.Append(text, cursor, text.Length - cursor);
                break;
            }
            if (open > cursor)
            {
                builder.Append(text, cursor, open - cursor);
            }
            int close = text.IndexOf('‖', open + 1);
            if (close < 0)
            {
                cursor = open + 1;
                continue;
            }
            cursor = close + 1;
        }
        return builder.ToString();
    }

    public static string Text(string tag, string fallback = "")
    {
        string value = TextManager.Get(Prefix + tag).Value;
        if (!string.IsNullOrWhiteSpace(value)) { return value; }
        return string.IsNullOrEmpty(fallback) ? tag : fallback;
    }

    public static string? Optional(string tag)
    {
        string value = TextManager.Get(Prefix + tag).Value;
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public static string Format(string tag, string fallback, params (string Key, string Value)[] replacements)
    {
        // 非默认语言下 TagLString 会回退英文，此时 Loaded 仍为 false，所以用 Value 判空才能拿到兜底文本。
        string result = TextManager.Get(Prefix + tag).Value;
        if (string.IsNullOrWhiteSpace(result)) { return string.IsNullOrEmpty(fallback) ? tag : fallback; }

        foreach ((string key, string replacement) in replacements)
        {
            result = result.Replace("[" + key + "]", replacement, System.StringComparison.OrdinalIgnoreCase);
        }
        return result;
    }

    public static string Section(string key)
        => Text("section." + key);

    public static string Field(string key)
        => Text("field." + key);

    public static string Component(string componentName)
        => Text("component." + componentName.ToLowerInvariant(), componentName);

    // 组件属性名没有统一来源：Mod 作者可提供具体标签，否则退到通用标签，最后才用开发者描述或原始属性名。
    public static string Property(string componentName, string propertyName, string? developerDescription)
    {
        string key = propertyName.ToLowerInvariant();

        string specific = TextManager.Get(Prefix + "prop." + componentName.ToLowerInvariant() + "." + key).Value;
        if (!string.IsNullOrWhiteSpace(specific)) { return specific; }

        string generic = TextManager.Get(Prefix + "prop.generic." + key).Value;
        if (!string.IsNullOrWhiteSpace(generic)) { return generic; }

        if (!string.IsNullOrWhiteSpace(developerDescription)) { return FirstSentence(developerDescription!); }

        return propertyName;
    }

    private static Dictionary<Identifier, string>? afflictionTypeNames;

    public static void Clear()
    {
        afflictionTypeNames = null;
    }

    public static string Affliction(Identifier identifier)
    {
        if (identifier.IsEmpty) { return string.Empty; }

        // 有些「创伤」其实是类型而非原型（damage 就是 internaldamage / blunttrauma 等共用的 type），
        // 查不到原型时必须继续往类型名与同类型子创伤降级，否则界面会漏出裸 identifier。
        string? overridden = Optional("affliction." + identifier.Value.ToLowerInvariant());
        if (overridden != null)
        {
            string cleanOverride = StripRichText(overridden).Trim();
            if (!string.IsNullOrWhiteSpace(cleanOverride)) { return cleanOverride; }
        }

        AfflictionPrefab? prefab = null;
        if (AfflictionPrefab.Prefabs.TryGet(identifier, out prefab) && prefab != null)
        {
            string name = ExtractPrefabAfflictionName(prefab);
            if (!string.IsNullOrWhiteSpace(name)) { return name; }
        }

        string byName = StripRichText(TextManager.Get("AfflictionName." + identifier).Value).Trim();
        if (IsMeaningfulName(byName, identifier)) { return byName; }

        string byType = StripRichText(TextManager.Get("AfflictionType." + identifier).Value).Trim();
        if (IsMeaningfulName(byType, identifier)) { return byType; }

        // 部分模组将多个子创伤归到同一 AfflictionType 下，仅给 type 配了翻译而未给各子 identifier 配翻译。
        if (prefab != null && !prefab.AfflictionType.IsEmpty && prefab.AfflictionType != identifier)
        {
            string? typeOverride = Optional("affliction." + prefab.AfflictionType.Value.ToLowerInvariant());
            if (!string.IsNullOrWhiteSpace(typeOverride))
            {
                string cleanTypeOverride = StripRichText(typeOverride).Trim();
                if (!string.IsNullOrWhiteSpace(cleanTypeOverride)) { return cleanTypeOverride; }
            }

            string prefabByType = StripRichText(TextManager.Get("AfflictionType." + prefab.AfflictionType).Value).Trim();
            if (IsMeaningfulName(prefabByType, prefab.AfflictionType)) { return prefabByType; }

            string prefabByName = StripRichText(TextManager.Get("AfflictionName." + prefab.AfflictionType).Value).Trim();
            if (IsMeaningfulName(prefabByName, prefab.AfflictionType)) { return prefabByName; }
        }

        // 反向按 AfflictionType 查找：药品 ReduceAffliction 常写 type="..."，
        // 当模组未单独定义 AfflictionType.<type> 时，从同类型的具体创伤原型中提取已翻译名称。
        string byChildPrefab = ResolveAfflictionNameByType(identifier);
        if (!string.IsNullOrWhiteSpace(byChildPrefab)) { return byChildPrefab; }

        return identifier.Value;
    }

    private static bool IsMeaningfulName(string candidate, Identifier identifier)
        => !string.IsNullOrWhiteSpace(candidate)
        && !string.Equals(candidate, identifier.Value, StringComparison.OrdinalIgnoreCase);

    private static string ExtractPrefabAfflictionName(AfflictionPrefab prefab)
    {
        string name = StripRichText(prefab.Name.Value).Trim();
        if (IsMeaningfulName(name, prefab.Identifier)) { return name; }

        string byKey = StripRichText(TextManager.Get("AfflictionName." + prefab.Identifier).Value).Trim();
        if (IsMeaningfulName(byKey, prefab.Identifier)) { return byKey; }

        return string.Empty;
    }

    private static string ResolveAfflictionNameByType(Identifier typeId)
    {
        if (afflictionTypeNames == null)
        {
            afflictionTypeNames = new Dictionary<Identifier, string>();
            foreach (AfflictionPrefab p in AfflictionPrefab.Prefabs)
            {
                if (p == null || p.AfflictionType.IsEmpty) { continue; }
                if (afflictionTypeNames.ContainsKey(p.AfflictionType)) { continue; }
                string name = ExtractPrefabAfflictionName(p);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    afflictionTypeNames[p.AfflictionType] = name;
                }
            }
        }

        return afflictionTypeNames.TryGetValue(typeId, out string? resolved) ? resolved : string.Empty;
    }

    public static string Skill(Identifier identifier)
    {
        string name = StripRichText(TextManager.Get("SkillName." + identifier).Value).Trim();
        return string.IsNullOrWhiteSpace(name) ? identifier.Value : name;
    }

    public static string Item(Identifier identifier)
    {
        if (identifier.IsEmpty) { return string.Empty; }
        if (ItemPrefab.Prefabs.TryGet(identifier, out ItemPrefab? prefab) && prefab != null)
        {
            string name = StripRichText(prefab.Name.Value).Trim();
            if (!string.IsNullOrWhiteSpace(name)) { return name; }
        }
        string byEntityName = StripRichText(TextManager.Get("EntityName." + identifier).Value).Trim();
        if (!string.IsNullOrWhiteSpace(byEntityName)) { return byEntityName; }
        return identifier.Value;
    }

    private static string FirstSentence(string text)
    {
        int cut = text.IndexOf(". ", System.StringComparison.Ordinal);
        return cut > 0 ? text.Substring(0, cut + 1) : text;
    }
}
