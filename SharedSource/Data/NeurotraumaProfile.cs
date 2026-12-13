using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma;

namespace BaroInsight.Data;

internal enum ScriptTokenKind
{
    /// <summary>某个创伤被施加或减少。</summary>
    Affliction,

    /// <summary>一句纯文本，取自 iteminfo.nt.* 标签。</summary>
    Literal
}

/// <summary>
/// 脚本效果里最小的可着色单位。颜色默认由创伤本身的性质推导：
/// 施加有益状态、清除有害状态算收益；施加有害状态、清除有益状态算代价。
/// </summary>
internal readonly struct ScriptToken
{
    public readonly ScriptTokenKind Kind;
    public readonly string Key;

    /// <summary>数值下限；与 High 相同表示单一数值。0 表示不显示数值。</summary>
    public readonly float Low;

    public readonly float High;

    /// <summary>动作方向：施加或减少。仅用于着色推导。</summary>
    public readonly bool Remove;

    /// <summary>动词前缀标签，空串表示不加。器官摘取这类「结果清单」不加动词更易读。</summary>
    public readonly string VerbKey;

    /// <summary>强制指定颜色，忽略自动推导。</summary>
    public readonly bool ForceTone;

    public readonly LineKind Tone;

    private ScriptToken(ScriptTokenKind kind, string key, float low, float high, bool remove, string verbKey, bool forceTone, LineKind tone)
    {
        Kind = kind;
        Key = key;
        Low = low;
        High = high;
        Remove = remove;
        VerbKey = verbKey;
        ForceTone = forceTone;
        Tone = tone;
    }

    /// <summary>「施加 X」，用于成功时新增的状态。</summary>
    public static ScriptToken Apply(string identifier, float amount = 0f)
        => new ScriptToken(ScriptTokenKind.Affliction, identifier, amount, amount, remove: false, "nt.shared.apply", forceTone: false, LineKind.Neutral);

    /// <summary>随条件波动的施加量，写成 `x ~ y`。</summary>
    public static ScriptToken Apply(string identifier, float low, float high)
        => new ScriptToken(ScriptTokenKind.Affliction, identifier, low, high, remove: false, "nt.shared.apply", forceTone: false, LineKind.Neutral);

    /// <summary>「移除 X」，用于被清除掉的状态。</summary>
    public static ScriptToken Reduce(string identifier, float amount = 0f)
        => new ScriptToken(ScriptTokenKind.Affliction, identifier, amount, amount, remove: true, "nt.shared.remove", forceTone: false, LineKind.Neutral);

    /// <summary>随条件波动的清除量。</summary>
    public static ScriptToken Reduce(string identifier, float low, float high)
        => new ScriptToken(ScriptTokenKind.Affliction, identifier, low, high, remove: true, "nt.shared.remove", forceTone: false, LineKind.Neutral);

    /// <summary>不带动词的裸条目，用于「摘除时 / 移植时」这类结果清单。</summary>
    public static ScriptToken Bare(string identifier, float amount = 0f, bool remove = false)
        => new ScriptToken(ScriptTokenKind.Affliction, identifier, amount, amount, remove, string.Empty, forceTone: false, LineKind.Neutral);

    /// <summary>XML 的 isbuff 与实际利弊不符时强制指定颜色。</summary>
    public static ScriptToken BareAs(string identifier, LineKind tone, float amount = 0f, bool remove = false)
        => new ScriptToken(ScriptTokenKind.Affliction, identifier, amount, amount, remove, string.Empty, forceTone: true, tone);

    public static ScriptToken Text(string key, LineKind tone = LineKind.Neutral)
        => new ScriptToken(ScriptTokenKind.Literal, key, 0f, 0f, remove: false, string.Empty, forceTone: true, tone);
}

internal readonly struct ScriptRow
{
    public readonly string LabelKey;
    public readonly ScriptToken[] Tokens;

    public ScriptRow(string labelKey, ScriptToken[] tokens)
    {
        LabelKey = labelKey;
        Tokens = tokens;
    }
}

/// <summary>
/// 精神创伤（Neurotrauma CS）的物品效果表。
///
/// 该模组的部分物品把效果注册在运行时的脚本回调里，XML 中没有对应的状态效果声明，
/// 物品原型上也读不到任何痕迹。这些物品的提示若只看 XML 会完全空白，因此在本表内
/// 按 identifier 记录它们在游戏中的实际行为，供 NeurotraumaExtractor 渲染。
///
/// 只收录「XML 里查不到任何效果」的物品：有 SuitableTreatment 的那些已经会显示「可治疗」行，
/// 再补脚本描述属于重复。表只在模组启用时才被查询，未启用时不产生任何开销。
/// </summary>
internal static class NeurotraumaProfile
{
    private const string PackageNameFragment = "Neurotrauma";

    private static bool? active;

    /// <summary>
    /// 按内容包名判断而不是按 prefab 的归属包：这些效果是按 identifier 注册的，
    /// 即使某个物品被别的模组覆盖、ContentFile 已不属于精神创伤，对应效果依然生效。
    /// </summary>
    public static bool IsActive
    {
        get
        {
            active ??= ContentPackageManager.EnabledPackages.All.Any(
                p => p?.Name != null && p.Name.IndexOf(PackageNameFragment, StringComparison.OrdinalIgnoreCase) >= 0);
            return active.Value;
        }
    }

    public static void Clear() => active = null;

    public static bool TryGet(string? identifier, out ScriptRow[] rows)
    {
        if (string.IsNullOrEmpty(identifier) || !table.TryGetValue(identifier!, out ScriptRow[]? found))
        {
            rows = Array.Empty<ScriptRow>();
            return false;
        }
        rows = found;
        return true;
    }

    /// <summary>创伤是「有益状态」还是「有害状态」。查不到原型时返回 false，调用方按中性处理。</summary>
    public static bool TryGetIsBuff(string identifier, out bool isBuff)
    {
        if (AfflictionPrefab.Prefabs.TryGet(identifier.ToIdentifier(), out AfflictionPrefab? prefab) && prefab != null)
        {
            isBuff = prefab.IsBuff;
            return true;
        }
        isBuff = false;
        return false;
    }

    // 每条前置条件单独成行：标签相同但值不同，不会被 InfoSection 的整行去重吞掉。
    private static ScriptRow Req(string key) => new ScriptRow("nt.branch.req", new[] { ScriptToken.Text(key) });

    private static ScriptRow Row(string labelKey, params ScriptToken[] tokens) => new ScriptRow(labelKey, tokens);

    private static readonly Dictionary<string, ScriptRow[]> table = BuildTable();

    private static Dictionary<string, ScriptRow[]> BuildTable()
    {
        var t = new Dictionary<string, ScriptRow[]>(StringComparer.OrdinalIgnoreCase);

        // ---------- 外科链：手术刀 → 止血钳 → 牵开器 → 钻孔 / 锯骨 ----------
        t["advscalpel"] = new[]
        {
            Req("nt.req.nostasis"),
            Req("nt.req.canoperate"),
            Req("nt.req.noincision"),
            Row("nt.branch.use",
                ScriptToken.Apply("surgeryincision"),
                ScriptToken.Reduce("suturedi"),
                ScriptToken.Reduce("plastercast"),
                ScriptToken.Reduce("bandaged")),
            Row("nt.branch.fail",
                ScriptToken.Apply("bleeding", 15f),
                ScriptToken.Apply("lacerations", 10f))
        };

        t["advhemostat"] = new[]
        {
            Req("nt.req.nostasis"),
            Req("nt.req.canoperate"),
            Req("nt.req.incision99"),
            Req("nt.req.noclamp"),
            Row("nt.branch.use", ScriptToken.Apply("clampedbleeding"))
        };

        t["advretractors"] = new[]
        {
            Req("nt.req.nostasis"),
            Req("nt.req.canoperate"),
            Req("nt.req.clamp99"),
            Req("nt.req.noretract"),
            Row("nt.branch.use", ScriptToken.Apply("retractedskin")),
            Row("nt.branch.fail", ScriptToken.Apply("internaldamage", 10f))
        };

        t["surgicaldrill"] = new[]
        {
            Req("nt.req.nostasis"),
            Req("nt.req.canoperate"),
            Req("nt.req.retract99"),
            Req("nt.req.nodrill"),
            Row("nt.branch.use", ScriptToken.Apply("drilledbones")),
            Row("nt.branch.fail",
                ScriptToken.Apply("burn", 12f),
                ScriptToken.Apply("internaldamage", 10f))
        };

        t["surgerysaw"] = new[]
        {
            Req("nt.req.nostasis"),
            Req("nt.req.canoperate"),
            Req("nt.req.retract99"),
            Row("nt.branch.use", ScriptToken.Apply("sawedbones")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.sawtorso")),
            Row("nt.branch.fail",
                ScriptToken.Apply("bleeding", 15f),
                ScriptToken.Apply("internaldamage", 6f),
                ScriptToken.Apply("lacerations", 4f))
        };

        t["tweezers"] = new[]
        {
            Req("nt.req.nostasis"),
            Row("nt.label.cleanreq", ScriptToken.Text("nt.note.needretract99")),
            Row("nt.branch.clean",
                ScriptToken.Apply("lacerations", 5f),
                ScriptToken.Reduce("foreignbody", 3f, 10f),
                ScriptToken.Reduce("internaldamage"),
                ScriptToken.Reduce("blunttrauma")),
            Row("nt.label.fieldreq", ScriptToken.Text("nt.note.needwound")),
            Row("nt.branch.field",
                ScriptToken.Apply("lacerations", 5f),
                ScriptToken.Apply("traumaticshock", 5f),
                ScriptToken.Reduce("foreignbody", 3f, 10f)),
            Row("nt.branch.fail", ScriptToken.Apply("internaldamage", 6f)),
            Row("nt.branch.noprep",
                ScriptToken.Apply("bleeding", 1f),
                ScriptToken.Apply("lacerations", 0.5f),
                ScriptToken.Apply("stun", 0.1f),
                ScriptToken.Apply("intensepain"))
        };

        // ---------- 器官摘取刀：结果清单，不加动词 ----------
        t["organscalpel_liver"] = OrganScalpel("liverdamage", "liverremoved", failDamage: 20f, head: false);
        t["organscalpel_heart"] = OrganScalpel("heartdamage", "heartremoved", failDamage: 20f, head: false);
        t["organscalpel_kidneys"] = OrganScalpel("kidneydamage", "kidneyremoved", failDamage: 10f, head: false);
        t["organscalpel_lungs"] = OrganScalpel("lungdamage", "lungremoved", failDamage: 20f, head: false);
        t["organscalpel_brain"] = OrganScalpel("neurotrauma", "brainremoved", failDamage: 50f, head: true);

        // ---------- 骨科与植入 ----------
        t["gypsum"] = new[]
        {
            Req("nt.req.nostasis"),
            Req("nt.req.bandaged"),
            Req("nt.req.nocast"),
            Req("nt.req.nosurgeryincision"),
            Req("nt.req.limb"),
            Row("nt.branch.use",
                ScriptToken.Reduce("bandaged"),
                ScriptToken.Apply("plastercast"),
                ScriptToken.Reduce("fracturedextremity", 20f)),
            Row("nt.branch.note", ScriptToken.Text("nt.note.consumealways"))
        };

        t["osteosynthesisimplants"] = new[]
        {
            Req("nt.req.canoperate"),
            Req("nt.req.drill99"),
            Row("nt.branch.use",
                ScriptToken.Reduce("fracturedextremity"),
                ScriptToken.Reduce("fracturedskull"),
                ScriptToken.Reduce("fracturedneck"),
                ScriptToken.Reduce("fracturedribs"),
                ScriptToken.Reduce("drilledbones"),
                ScriptToken.Apply("stimulatedbonegrowth", 100f)),
            Row("nt.branch.fail",
                ScriptToken.Apply("bleeding", 5f),
                ScriptToken.Apply("internaldamage", 5f)),
            Row("nt.branch.note", ScriptToken.Text("nt.note.reusabledurability"))
        };

        t["spinalimplant"] = new[]
        {
            Req("nt.req.canoperate"),
            Req("nt.req.retract99"),
            Req("nt.req.spinalinjury"),
            Row("nt.branch.use", ScriptToken.Reduce("spinalcordinjury")),
            Row("nt.branch.fail",
                ScriptToken.Apply("bleeding", 5f),
                ScriptToken.Apply("internaldamage", 5f)),
            Row("nt.branch.note", ScriptToken.Text("nt.note.reusabledurability"))
        };

        // ---------- 血管 ----------
        t["endovascballoon"] = new[]
        {
            Req("nt.req.nostasis"),
            Req("nt.req.torso"),
            Req("nt.req.incision"),
            Req("nt.req.aorticrupture"),
            Row("nt.branch.use",
                ScriptToken.BareAs("balloonedaorta", LineKind.Positive, 100f),
                ScriptToken.Bare("internalbleeding", remove: true)),
            Row("nt.branch.note", ScriptToken.Text("nt.note.chanceconsume"))
        };

        // ---------- 注射与口服药 ----------
        t["adrenaline"] = new[]
        {
            Row("nt.branch.use",
                ScriptToken.Apply("afadrenaline", 55f),
                ScriptToken.Apply("adrenalinerush", 8f)),
            Row("nt.branch.ifarrest",
                ScriptToken.Reduce("cardiacarrest"),
                ScriptToken.Apply("fibrillation", 20f)),
            Row("nt.branch.note", ScriptToken.Text("nt.note.cardiacarrestonly"))
        };

        t["alienblood"] = new[]
        {
            Row("nt.branch.use",
                ScriptToken.Reduce("bloodloss", 15f, 20f),
                ScriptToken.Apply("hemotransfusionshock", 100f),
                ScriptToken.Apply("psychosis", 30f),
                ScriptToken.Apply("bloodpressure", 15f, 20f)),
            Row("nt.branch.risk", ScriptToken.Text("nt.note.shockdecay"))
        };

        t["antibloodloss1"] = new[]
        {
            Row("nt.branch.use", ScriptToken.Apply("afsaline", 30f, 50f)),
            Row("nt.branch.risk", ScriptToken.Apply("acidosis")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.overten"))
        };

        t["ringerssolution"] = new[]
        {
            Row("nt.branch.use", ScriptToken.Apply("afringerssolution", 30f, 50f)),
            Row("nt.branch.risk", ScriptToken.Apply("alkalosis")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.overten"))
        };

        t["thiamine"] = new[]
        {
            Row("nt.branch.use", ScriptToken.Apply("afthiamine", 30f, 50f)),
            Row("nt.branch.note", ScriptToken.Text("nt.note.organdamageheal")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.overten"))
        };

        t["immunosuppressant"] = new[]
        {
            Row("nt.branch.use", ScriptToken.Apply("afimmunosuppressant", 30f, 50f)),
            Row("nt.branch.use", ScriptToken.Text("nt.note.lowerimmunity")),
            Row("nt.branch.risk", ScriptToken.Apply("sepsis", 1f)),
            Row("nt.branch.note", ScriptToken.Text("nt.note.sepsischance")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.overten"))
        };

        t["propofol"] = new[]
        {
            Req("nt.req.anesthesia15"),
            Row("nt.branch.use",
                ScriptToken.Apply("anesthesia"),
                ScriptToken.Apply("afanaesthetic", 100f)),
            Row("nt.branch.note", ScriptToken.Text("nt.note.topup15"))
        };

        // ---------- 采血与诊断 ----------
        t["emptybloodpack"] = new[]
        {
            Req("nt.req.human"),
            Req("nt.req.bloodloss31"),
            Req("nt.req.condition"),
            Row("nt.branch.use", ScriptToken.Apply("bloodloss", 30f, 40f)),
            Row("nt.branch.produce", ScriptToken.Text("nt.note.bloodtypepack")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.tagscarried"))
        };

        t["bloodanalyzer"] = new[]
        {
            Req("nt.req.human"),
            Req("nt.req.condition50"),
            Req("nt.req.collector"),
            Row("nt.branch.use", ScriptToken.Apply("bloodloss", 1f, 3f)),
            Row("nt.branch.produce", ScriptToken.Text("nt.note.donorcard")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.readout")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.conditioncost"))
        };

        // ---------- 引流 ----------
        t["drainage"] = new[]
        {
            Req("nt.req.nostasis"),
            Req("nt.req.retract99"),
            Row("nt.branch.use",
                ScriptToken.Reduce("pneumothorax"),
                ScriptToken.BareAs("needlec", LineKind.Positive, remove: true),
                ScriptToken.Reduce("tamponade")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.chanceconsume"))
        };

        // ---------- 多功能手术刀 ----------
        t["multiscalpel"] = new[]
        {
            Row("nt.branch.mode", ScriptToken.Text("nt.note.modes")),
            Row("nt.branch.clean", ScriptToken.Text("nt.note.sameasadvscalpel")),
            Row("nt.branch.field", ScriptToken.Text("nt.note.sameastraumashears")),
            Row("nt.branch.use", ScriptToken.Text("nt.note.speedflex")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.modeswitch"))
        };

        // ---------- 断肢再植 ----------
        ScriptRow[] reattach =
        {
            Req("nt.req.limbslot"),
            Req("nt.req.sawedbones"),
            Row("nt.branch.use",
                ScriptToken.Reduce("sawedbones"),
                ScriptToken.Text("nt.note.regenerate")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.occupied"))
        };
        t["larm"] = reattach;
        t["rarm"] = reattach;
        t["lleg"] = reattach;
        t["rleg"] = reattach;

        // ---------- 移植器官 ----------
        ScriptRow[] Transplant(string organ) => new[]
        {
            Req("nt.req.torso"),
            Req("nt.req.retract99"),
            Req("nt.req.organremoved"),
            Row("nt.branch.transplant",
                ScriptToken.Bare(organ + "swap", remove: true),
                ScriptToken.Bare(organ + "removed", remove: true),
                ScriptToken.Bare(organ + "damage", remove: true)),
            Row("nt.branch.extra", ScriptToken.Text("nt.note.restore")),
            Row("nt.branch.note", ScriptToken.Text("nt.note.reusabledurability")),
            Row("nt.branch.risk", ScriptToken.Text("nt.note.organrejection"))
        };

        ScriptRow[] liver = Transplant("liver");
        ScriptRow[] heart = Transplant("heart");
        ScriptRow[] kidney = Transplant("kidney");
        ScriptRow[] lung = Transplant("lung");

        t["livertransplant"] = liver;
        t["livertransplant_q1"] = liver;
        t["hearttransplant"] = heart;
        t["hearttransplant_q1"] = heart;
        t["kidneytransplant"] = kidney;
        t["kidneytransplant_q1"] = kidney;
        t["lungtransplant"] = lung;
        t["lungtransplant_q1"] = lung;

        return t;
    }

    /// <summary>五把器官摘取刀结构完全一致，只差目标器官、部位与失败时的器官损伤量。</summary>
    private static ScriptRow[] OrganScalpel(string damageId, string removedId, float failDamage, bool head)
    {
        return new[]
        {
            Req("nt.req.nostasis"),
            Req(head ? "nt.req.head" : "nt.req.torso"),
            Req("nt.req.retracted"),
            Req("nt.req.organinplace"),
            Row("nt.branch.extract",
                ScriptToken.Bare(damageId, 100f),
                ScriptToken.Bare(removedId, 100f)),
            Row("nt.branch.fail",
                ScriptToken.Apply("bleeding", 15f),
                ScriptToken.Apply("organdamage", 5f),
                ScriptToken.Apply(damageId, failDamage)),
            Row("nt.branch.note", ScriptToken.Text("nt.note.organextractstate"))
        };
    }
}
