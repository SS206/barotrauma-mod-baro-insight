using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Text;
using Barotrauma;
using Microsoft.Xna.Framework;

namespace ItemInsight.Data;

internal static class ValueFormatter
{
    /// <summary>并列细项的统一连接符。</summary>
    public const string ListSeparator = " · ";

    /// <summary>层级标签的分隔符，例如「远程武器 / 装填时间」。与行内并列的 " | " 区分开，避免两种语义撞符号。</summary>
    public const string NestSeparator = " / ";

    public static string Number(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) { return "-"; }
        if (MathF.Abs(value) <= int.MaxValue && Math.Abs(value - MathF.Round(value)) < 0.005f)
        {
            return ((int)MathF.Round(value)).ToString(CultureInfo.InvariantCulture);
        }
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public static string Signed(float value)
        => value > 0f ? "+" + Number(value) : Number(value);

    // 部分基因每 0.1 秒只治疗 0.0025 点，常规精度会把它显示成零。
    public static string SignedAmount(float value)
        => value != 0 && MathF.Abs(value) < 0.01f
            ? value.ToString("+0.######;-0.######;0", CultureInfo.InvariantCulture)
            : Signed(value);

    public static string Percent(float ratio) => Number(ratio * 100f) + "%";

    public static string Seconds(float seconds) => Number(seconds) + "s";

    public static string Degrees(float degrees) => Number(degrees) + "°";

    /// <summary>游戏内部长度单位是像素，Cells 换算见 Physics.DisplayToRealWorldRatio。</summary>
    public static string Meters(float pixels) => Number(pixels * Physics.DisplayToRealWorldRatio) + "m";

    public static string Ratio(float multiplier) => "x" + Number(multiplier);

    /// <summary>标注可选补充信息，如概率与持续时间。</summary>
    public static string Note(string text) => string.IsNullOrWhiteSpace(text) ? string.Empty : " (" + text + ")";

    /// <summary>等级或熟练度影响的上下限，写成 `x ~ y`；两端相同时只给一个值。</summary>
    public static string Range(string low, string high)
    {
        if (string.IsNullOrEmpty(low)) { return high ?? string.Empty; }
        if (string.IsNullOrEmpty(high)) { return low; }
        return low == high ? low : low + " ~ " + high;
    }

    // ToString() 对数组和集合只会输出类型名，这里抽成可读列表。
    public static string Value(object value)
    {
        switch (value)
        {
            case null:
                return string.Empty;
            case float f:
                return Number(f);
            case double d:
                return Number((float)d);
            case bool b:
                return b ? Localization.Text("value.yes", "yes") : Localization.Text("value.no", "no");
            case Vector2 v2:
                return Number(v2.X) + ", " + Number(v2.Y);
            case string s:
                return s;
            case IEnumerable enumerable:
                var parts = enumerable.Cast<object>().Select(Value).Where(p => !string.IsNullOrEmpty(p)).ToArray();
                return string.Join(", ", parts);
            default:
                return value.ToString() ?? string.Empty;
        }
    }

    public static string Join(params string[] parts)
    {
        var builder = new StringBuilder();
        foreach (string part in parts)
        {
            if (string.IsNullOrWhiteSpace(part)) { continue; }
            if (builder.Length > 0) { builder.Append(ListSeparator); }
            builder.Append(part);
        }
        return builder.ToString();
    }

    public static string JoinList(System.Collections.Generic.IEnumerable<string> parts) => Join(parts.ToArray());
}
