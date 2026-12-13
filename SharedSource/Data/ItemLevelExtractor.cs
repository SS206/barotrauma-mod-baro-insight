using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma;
using Barotrauma.Items.Components;

namespace BaroInsight.Data;

internal static class ItemLevelExtractor
{
    public static void Extract(Item item, ItemDescriptor descriptor, bool modding)
    {
        ItemPrefab? prefab = item.Prefab;
        if (prefab == null) { return; }

        ExtractCrafting(prefab, descriptor);
        ExtractRequirements(item, descriptor);
        ExtractTreatments(prefab, descriptor);
        if (modding) { ExtractModdingInfo(prefab, descriptor); }
    }

    /// <summary>
    /// 这个物品能治哪些创伤。原版与精神创伤都用 SuitableTreatment 声明，
    /// 但游戏只提供「物品 → 某创伤适配度」的单向查询，只能反查。
    /// </summary>
    private static void ExtractTreatments(ItemPrefab prefab, ItemDescriptor descriptor)
    {
        IReadOnlyList<(Identifier Id, float Suitability)> treatments = TreatmentLookup.For(prefab);
        if (treatments.Count == 0) { return; }

        InfoSection effects = descriptor.GetOrAddSection(
            Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);

        List<string> parts = treatments
            .OrderByDescending(t => t.Suitability)
            .Select(t => Localization.Affliction(t.Id) + " " + ValueFormatter.Number(t.Suitability))
            .ToList();

        effects.Add(Localization.Field("treats"), string.Join(ValueFormatter.ListSeparator, parts), LineKind.Positive);
    }

    /// <summary>商店等界面没有 Item 实例，只能按原型输出能脱离实例得到的那部分。</summary>
    public static void ExtractFromPrefab(ItemPrefab prefab, ItemDescriptor descriptor, bool modding)
    {
        ExtractCrafting(prefab, descriptor);
        ExtractTreatments(prefab, descriptor);
        if (modding) { ExtractModdingInfo(prefab, descriptor); }
    }

    /// <summary>制造与拆解只在按住情境键时出现。</summary>
    private static void ExtractCrafting(ItemPrefab prefab, ItemDescriptor descriptor)
    {
        if (prefab.FabricationRecipes != null && prefab.FabricationRecipes.Count > 0)
        {
            InfoSection crafting = descriptor.GetOrAddSection(
                Localization.Section("crafting"), SectionPriority.Crafting, SectionGate.ShiftHeld);

            foreach (FabricationRecipe recipe in prefab.FabricationRecipes.Values)
            {
                string fabricator = !recipe.SuitableFabricatorIdentifiers.IsDefaultOrEmpty
                    ? string.Join(", ", recipe.SuitableFabricatorIdentifiers.Select(Localization.Item))
                    : Localization.Text("anyfabricator", "Fabricator");

                crafting.Add(Localization.Field("fabricator"), ValueFormatter.Join(
                    fabricator,
                    recipe.RequiredTime > 0f ? ValueFormatter.Seconds(recipe.RequiredTime) : string.Empty,
                    recipe.Amount > 1 ? "x" + ValueFormatter.Number(recipe.Amount) : string.Empty));

                if (!recipe.RequiredSkills.IsDefaultOrEmpty)
                {
                    crafting.Add(Localization.Field("requiredskill"), string.Join(ValueFormatter.ListSeparator,
                        recipe.RequiredSkills.Select(s => Localization.Skill(s.Identifier) + " " + ValueFormatter.Number(s.Level))));
                }

                if (!recipe.RequiredItems.IsDefaultOrEmpty)
                {
                    crafting.Add(Localization.Field("requiredmaterial"),
                        string.Join(ValueFormatter.ListSeparator, recipe.RequiredItems.Select(DescribeRequiredItem).Where(s => !string.IsNullOrEmpty(s))));
                }
            }
        }

        if (prefab.AllowDeconstruct && !prefab.DeconstructItems.IsDefaultOrEmpty)
        {
            InfoSection crafting = descriptor.GetOrAddSection(
                Localization.Section("crafting"), SectionPriority.Crafting, SectionGate.ShiftHeld);

            if (!TryAddGeneProbabilities(prefab, crafting))
            {
                var outputs = prefab.DeconstructItems
                    .Select(d => d.Amount > 1
                        ? Localization.Item(d.ItemIdentifier) + " x" + ValueFormatter.Number(d.Amount)
                        : Localization.Item(d.ItemIdentifier));
                crafting.AddIfNotEmpty(Localization.Field("deconstruct"), ValueFormatter.JoinList(outputs));
            }
        }

        // 反向数据：这个物品自己能被哪些东西拆出来，拆解表只记在产出侧。
        string sources = DeconstructSourceCache.Describe(DeconstructSourceCache.For(prefab.Identifier));
        if (!string.IsNullOrWhiteSpace(sources))
        {
            InfoSection crafting = descriptor.GetOrAddSection(
                Localization.Section("crafting"), SectionPriority.Crafting, SectionGate.ShiftHeld);
            crafting.Add(Localization.Field("deconstructsource"), sources);
        }
    }

    // 单次抽取时，基因概率以整个配方为分母，强度概率只以该基因的总权重为分母。
    private static bool TryAddGeneProbabilities(ItemPrefab prefab, InfoSection crafting)
    {
        if (prefab.Identifier != "geneticmaterial_unresearched" ||
            !prefab.RandomDeconstructionOutput || prefab.RandomDeconstructionOutputAmount != 1)
        {
            return false;
        }

        var entries = prefab.DeconstructItems.Where(d => d.Commonness > 0f).ToList();
        float total = entries.Sum(d => d.Commonness);
        if (total <= 0f || !float.IsFinite(total) || entries.Any(d => d.CopyCondition)) { return false; }

        var genes = entries.GroupBy(d => d.ItemIdentifier).Select(gene =>
        {
            float weight = gene.Sum(d => d.Commonness);
            var tiers = gene.GroupBy(d => (d.OutConditionMin, d.OutConditionMax))
                .OrderBy(t => t.Key.OutConditionMin).ThenBy(t => t.Key.OutConditionMax)
                .Select(t => ValueFormatter.Range(ValueFormatter.Percent(t.Key.OutConditionMin),
                    ValueFormatter.Percent(t.Key.OutConditionMax))
                    + ValueFormatter.Note(ValueFormatter.Percent(t.Sum(d => d.Commonness) / weight)));
            return (Name: GeneName(gene.Key), Chance: ValueFormatter.Percent(weight / total),
                Strength: ValueFormatter.JoinList(tiers));
        });

        // 原版所有基因共用一组强度区间，只列一次。不同分布分别列在对应基因前。
        crafting.Add(Localization.Field("genechance"));
        foreach (var group in genes.GroupBy(gene => gene.Strength))
        {
            crafting.Add(Localization.Field("genestrength"), group.Key);
            foreach (var gene in group)
            {
                crafting.Add(gene.Name, gene.Chance);
            }
        }
        return true;
    }

    private static string GeneName(Identifier id)
    {
        // 原版物品名共用 [type] 模板，物种名由 GeneticMaterial 组件指定。
        if (ItemPrefab.Prefabs.TryGet(id, out ItemPrefab? gene) && gene != null)
        {
            string? key = gene.ConfigElement?.GetChildElement("GeneticMaterial")?.GetAttributeString("nameidentifier", "");
            if (!string.IsNullOrWhiteSpace(key))
            {
                string name = Localization.StripRichText(TextManager.Get(key).Value).Trim();
                if (name.Length > 0) { return name; }
                return id.Value;
            }
        }
        return Localization.Item(id);
    }

    // 对齐原版 Fabricator 显示逻辑：优先 OverrideHeader，按标签声明时解析为对应物品名或标签翻译，避免裸 tag。
    private static string DescribeRequiredItem(FabricationRecipe.RequiredItem required)
    {
        string name = Localization.StripRichText(required.OverrideHeader?.Value).Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            if (required is FabricationRecipe.RequiredItemByTag tagged)
            {
                name = DescribeTaggedRequiredItem(tagged);
            }
            else
            {
                name = Localization.StripRichText(required.FirstMatchingPrefab?.Name.Value).Trim();
                if (string.IsNullOrWhiteSpace(name) && required is FabricationRecipe.RequiredItemByIdentifier byId)
                {
                    name = Localization.Item(byId.ItemPrefabIdentifier);
                }
                if (string.IsNullOrWhiteSpace(name) && !required.DefaultItem.IsEmpty)
                {
                    name = Localization.Item(required.DefaultItem);
                }
            }
        }

        if (string.IsNullOrWhiteSpace(name)) { return string.Empty; }
        return required.Amount > 1 ? name + " x" + ValueFormatter.Number(required.Amount) : name;
    }

    private static string DescribeTaggedRequiredItem(FabricationRecipe.RequiredItemByTag tagged)
    {
        List<ItemPrefab> visible = tagged.ItemPrefabs
            .Where(ip => ip != null && !ip.HideInMenus)
            .OrderBy(ip => ip.DefaultPrice?.Price ?? 0)
            .ToList();

        IEnumerable<ItemPrefab> candidates = visible.Count > 0
            ? visible
            : tagged.ItemPrefabs.Where(ip => ip != null);

        List<string> names = candidates
            .Select(ip => Localization.StripRichText(ip.Name.Value).Trim())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct()
            .ToList();

        if (names.Count == 1) { return names[0]; }
        if (names.Count == 2) { return names[0] + ValueFormatter.NestSeparator + names[1]; }

        string byItemTag = Localization.StripRichText(TextManager.Get("itemtag." + tagged.Tag).Value).Trim();
        if (!string.IsNullOrWhiteSpace(byItemTag)) { return byItemTag; }

        string byEntityName = Localization.StripRichText(TextManager.Get("entityname." + tagged.Tag).Value).Trim();
        if (!string.IsNullOrWhiteSpace(byEntityName)) { return byEntityName; }

        if (names.Count > 2)
        {
            if (!tagged.DefaultItem.IsEmpty)
            {
                string defaultName = Localization.Item(tagged.DefaultItem);
                if (!string.IsNullOrWhiteSpace(defaultName)) { return defaultName + " ..."; }
            }
            return names[0] + ValueFormatter.NestSeparator + names[1] + " ...";
        }

        return tagged.Tag.Value;
    }

    private static void ExtractRequirements(Item item, ItemDescriptor descriptor)
    {
        var skills = new List<string>();
        var items = new List<string>();

        foreach (ItemComponent component in item.Components)
        {
            foreach (Skill skill in component.RequiredSkills)
            {
                string text = Localization.Skill(skill.Identifier) + " " + ValueFormatter.Number(skill.Level);
                if (!skills.Contains(text)) { skills.Add(text); }
            }

            if (component.RequiredItems == null) { continue; }

            foreach (KeyValuePair<RelatedItem.RelationType, List<RelatedItem>> group in component.RequiredItems)
            {
                string relation = Localization.Text("relation." + group.Key.ToString().ToLowerInvariant(), group.Key.ToString());
                foreach (RelatedItem related in group.Value)
                {
                    string names = string.Join(", ", related.Identifiers.Select(Localization.Item).Where(s => !string.IsNullOrEmpty(s)));
                    if (string.IsNullOrWhiteSpace(names)) { continue; }
                    string text = relation + " " + names;
                    if (!items.Contains(text)) { items.Add(text); }
                }
            }
        }

        if (skills.Count == 0 && items.Count == 0) { return; }

        InfoSection requirements = descriptor.GetOrAddSection(
            Localization.Section("requirements"), SectionPriority.Requirements, SectionGate.ShiftHeld);

        if (skills.Count > 0) { requirements.Add(Localization.Field("requiredskill"), string.Join(ValueFormatter.ListSeparator, skills)); }
        foreach (string text in items) { requirements.Add(Localization.Field("requireditem"), text); }
    }

    private static void ExtractModdingInfo(ItemPrefab prefab, ItemDescriptor descriptor)
    {
        InfoSection properties = descriptor.GetOrAddSection(
            Localization.Section("properties"), SectionPriority.Modding, SectionGate.Modding);

        // 分类是标志枚举，组合值直接转字符串会得到 "Material, Legacy" 这种查不到标签的形式，取第一个有效位即可。
        string categoryName = Enum.GetValues<MapEntityCategory>()
            .Where(c => c != MapEntityCategory.None && prefab.Category.HasFlag(c))
            .Select(c => c.ToString())
            .FirstOrDefault() ?? "None";
        properties.Add(Localization.Field("category"), Localization.Text("category." + categoryName.ToLowerInvariant(), categoryName));

        if (prefab.Tags != null && prefab.Tags.Any())
        {
            properties.Add(Localization.Field("tags"), string.Join(", ", prefab.Tags.Select(t => t.Value).OrderBy(t => t).Take(12)));
        }

        if (prefab.MaxStackSize > 1)
        {
            string value = ValueFormatter.Number(prefab.MaxStackSize);
            if (prefab.MaxStackSizeCharacterInventory > 0 && prefab.MaxStackSizeCharacterInventory != prefab.MaxStackSize)
            {
                value += " (" + ValueFormatter.Number(prefab.MaxStackSizeCharacterInventory) + ")";
            }
            properties.Add(Localization.Field("stacksize"), value);
        }

        if (prefab.DefaultPrice != null && prefab.DefaultPrice.Price > 0)
        {
            properties.Add(Localization.Field("price"), ValueFormatter.Number(prefab.DefaultPrice.Price));
        }

        properties.Add(Localization.Field("identifier"), prefab.Identifier.Value);
    }
}
