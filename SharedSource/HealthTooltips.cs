using System;
using System.Linq;
using System.Reflection;
using System.Text;
using Barotrauma;
using BaroInsight.Data;
using Microsoft.Xna.Framework;

namespace BaroInsight;

internal static class HealthTooltips
{
    private static readonly FieldInfo? tooltip = typeof(CharacterHealth).GetField("afflictionTooltip",
        BindingFlags.Instance | BindingFlags.NonPublic);
    private static View? view;
    private static WeakReference<Affliction>? failedHover;

    public static void Poll(float deltaTime)
    {
        try
        {
            if (!Settings.Health || CharacterHealth.OpenHealthWindow is not { } health ||
                GUI.MouseOn?.UserData is not Affliction a)
            {
                Reset();
                return;
            }
            if (failedHover != null && failedHover.TryGetTarget(out var failed) && failed == a) { return; }
            if (tooltip == null) { throw new MissingFieldException("CharacterHealth.afflictionTooltip"); }
            if (tooltip.GetValue(health) is not GUIListBox box || box.UserData != a)
            {
                Reset();
                return;
            }
            if (view?.Box != box)
            {
                Reset();
                if (box.Content.GetChildByUserData("description") is not GUITextBlock description ||
                    box.Content.GetChildByUserData("label") == null) { return; }
                view = new View(box, description);
            }
            view.Update(health, a, deltaTime, PlayerInput.KeyDown(InputType.ContextualCommand));
        }
        catch (Exception ex)
        {
            Reset();
            if (GUI.MouseOn?.UserData is Affliction failed) { failedHover = new(failed); }
            Commands.ReportError(ex);
        }
    }

    public static void Reset()
    {
        var old = view;
        view = null;
        failedHover = null;
        try { old?.Restore(); }
        catch (Exception ex) { Commands.ReportError(ex); }
    }

    // 只持有当前悬停框。原版负责标题、描述和患者数据，我们只管理追加的文本。
    private sealed class View
    {
        public readonly GUIListBox Box;
        private readonly GUITextBlock description;
        private readonly Point size, offset, descriptionSize;
        private readonly (GUIComponent Child, Point Size)[] original;
        private readonly bool autoHide, barVisible, barEnabled;
        private GUITextBlock? text;
        private bool expanded;
        private float elapsed, strength = float.NaN, maxVitality;
        private AfflictionPrefab.Effect? stage;
        private string? previous;
        private Point resolution;
        private float descriptionHeight;

        public View(GUIListBox box, GUITextBlock description)
        {
            Box = box;
            this.description = description;
            size = box.Rect.Size;
            offset = box.RectTransform.AbsoluteOffset;
            descriptionSize = description.Rect.Size;
            original = box.Content.Children.Select(c => (c, c.Rect.Size)).ToArray();
            autoHide = box.AutoHideScrollBar;
            barVisible = box.ScrollBarVisible;
            barEnabled = box.ScrollBarEnabled;
        }

        public void Update(CharacterHealth health, Affliction a, float dt, bool shift)
        {
            elapsed += dt;
            var current = a.GetActiveEffect();
            var screen = new Point(GameMain.GraphicsWidth, GameMain.GraphicsHeight);
            bool changed = current != stage || expanded != shift || screen != resolution ||
                descriptionHeight != description.TextSize.Y;
            if (changed || (elapsed >= 0.2f && (strength != a.Strength || maxVitality != health.MaxVitality)))
            {
                elapsed = 0;
                strength = a.Strength;
                maxVitality = health.MaxVitality;
                stage = current;
                expanded = shift;
                resolution = screen;
                descriptionHeight = description.TextSize.Y;
                string rich = Render(AfflictionEffectExtractor.Build(health, a, shift), a.Prefab, shift);
                if (rich.Length == 0) { Restore(); return; }
                if (changed || rich != previous) { Layout(rich); }
                previous = rich;
            }
        }

        private void Layout(string rich)
        {
            if (text == null)
            {
                text = new GUITextBlock(new RectTransform(new Point(Box.Content.Rect.Width, 32), Box.Content.RectTransform),
                    "", null, GUIStyle.SmallFont, Alignment.TopLeft, wrap: true) { CanBeFocused = false };
                Box.AutoHideScrollBar = false;
                Box.ScrollBarEnabled = false;
                Box.ScrollBarVisible = false;
                Box.UpdateDimensions();
            }

            int width = Box.Content.Rect.Width;
            text.RectTransform.Resize(new Point(width, 32));
            text.TextScale = 1f;
            text.Text = RichString.Rich(rich);
            int descriptionPixels = Math.Max(descriptionSize.Y, (int)Math.Ceiling(descriptionHeight) + 10);
            int header = original.Sum(row => row.Child == description ? descriptionPixels : row.Size.Y)
                + (int)Math.Ceiling(Box.Padding.Y + Box.Padding.W) + Box.Spacing * (original.Length + 1) + 10;
            int available = Math.Max(1, resolution.Y - header - 18);
            // TextSize 是换行后、缩放前的尺寸。仅在整屏都放不下时缩小追加文字。
            if (text.TextSize.Y > available) { text.TextScale = available / text.TextSize.Y; }
            int height = (int)Math.Ceiling(text.TextSize.Y * text.TextScale) + 10;
            ResizeFrame(new Point(size.X, header + height), descriptionPixels);
            text.RectTransform.Resize(new Point(Box.Content.Rect.Width, height));
            int y = Math.Clamp(offset.Y, 0, Math.Max(0, resolution.Y - Box.Rect.Height - 4));
            int x = Box.RectTransform.AbsoluteOffset.X
                + Math.Clamp(Box.Rect.X, 0, Math.Max(0, resolution.X - Box.Rect.Width)) - Box.Rect.X;
            Box.RectTransform.AbsoluteOffset = new Point(x, y);
            FinishLayout();
        }

        private void ResizeFrame(Point frameSize, int descriptionPixels)
        {
            // 父容器改变高度会按比例拉伸原版标题和描述，必须在更新内容区后固定各行高度。
            Box.RectTransform.Resize(frameSize);
            Box.UpdateDimensions();
            foreach (var (child, originalSize) in original)
            {
                child.RectTransform.Resize(child == description
                    ? new Point(descriptionSize.X, descriptionPixels) : originalSize);
            }
        }

        private void FinishLayout()
        {
            Box.UpdateScrollBarSize();
            Box.BarScroll = 0;
            Box.RecalculateChildren();
        }

        public void Restore()
        {
            if (text == null) { return; }
            text.RectTransform.Parent = null;
            text = null;
            previous = null;
            Box.AutoHideScrollBar = autoHide;
            Box.ScrollBarEnabled = barEnabled;
            Box.ScrollBarVisible = barVisible;
            ResizeFrame(size, descriptionSize.Y);
            Box.RectTransform.AbsoluteOffset = offset;
            FinishLayout();
        }
    }

    private static string Render(ItemDescriptor descriptor, AfflictionPrefab prefab, bool expanded)
    {
        var result = new StringBuilder();
        if (!descriptor.IsEmpty)
        {
            if (expanded) { Header(AfflictionEffectExtractor.T("stages")); }
            foreach (var section in descriptor.Sections)
            {
                if (section.IsEmpty && !expanded) { continue; }
                Header(section.Title);
                if (section.IsEmpty) { result.Append("\n  ").Append(AfflictionEffectExtractor.T("nodata")); }
                foreach (var line in section.Lines) { result.Append('\n').Append(line.ToRichText()); }
            }
        }
        AppendModSource(result, prefab);
        return result.ToString();

        void Header(string title)
        {
            if (result.Length > 0) { result.Append('\n'); }
            result.Append("‖color:").Append(BaroInsightStyle.HeaderColor).Append("‖-- ")
                .Append(Localization.StripRichText(title)).Append(" --‖end‖");
        }
    }

    private static void AppendModSource(StringBuilder result, AfflictionPrefab prefab)
    {
        ContentPackage? package = prefab.ContentPackage;
        if (package == null || package == GameMain.VanillaContent) { return; }
        if (result.Length > 0) { result.Append('\n'); }
        result.Append("‖color:").Append(package.GetAccentColor().ToStringHex()).Append("‖")
            .Append(Localization.StripRichText(package.Name)).Append("‖color:end‖");
    }
}
