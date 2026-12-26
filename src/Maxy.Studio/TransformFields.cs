using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Viewport
{
    // Proportions are a local editing preference. No lock flag enters the scene or build.
    public bool LinkScale { get; set; }
}

sealed partial class Studio
{
    const string FixedSizeReason = "此示例的控制对象使用固定碰撞尺寸，不能缩放。";
    const string PlanarReason = "此示例的平面玩法固定高度和倾斜角，可调整 X、Z 位置及 Y 旋转。";

    void TransformFields(Controls body, int[] indices, Func<bool> current, Action sync)
    {
        var infos = indices.Select(i => view.Scene.Items[i].Kind).Distinct()
            .Select(kind => project.Module.Prefabs.First(p => p.Kind == kind)).ToArray();
        bool planar = infos.Any(p => p.Grounded);
        bool fixedSize = infos.Any(p => p.FixedSize);
        float min = infos.Max(p => p.MinScale), max = infos.Min(p => p.MaxScale);
        void RowField(string title, string key, Func<Node, int, float> read, Func<Node, int, float, Node> write,
            int mask, float step, bool scale = false)
        {
            var titleLabel = Label(title, Gray, 12);
            Control heading = titleLabel;
            if (scale)
            {
                var toggle = ProportionButton(() => view.LinkScale, v => view.LinkScale = v);
                toggle.Tag = "Scale.Lock";
                toggle.IsEnabled = !fixedSize;
                heading = Columns("*,22", titleLabel, toggle);
            }
            int first = mask == 2 ? 1 : 0;
            var inputs = new TextBox[3];
            void RefreshAxes()
            {
                if (!view.LinkScale || !scale) return;
                var items = view.Scene.Items;
                for (int i = 0; i < 3; i++)
                {
                    float value = read(items[indices[0]], i);
                    inputs[i].Text = indices.All(j => read(items[j], i) == value) ? FormatNumber(value) : "";
                }
            }
            Control Axis(int i)
            {
                bool enabled = (mask & 1 << i) != 0;
                var color = i switch { 0 => "EE8E8A", 1 => "9DCB86", _ => "87B9EF" };
                var axis = Label("XYZ"[i].ToString(), enabled ? color : "919191", 11, true);
                axis.TextAlignment = Avalonia.Media.TextAlignment.Center;
                axis.HorizontalAlignment = HorizontalAlignment.Stretch;
                string tag = key + "." + "XYZ"[i];
                axis.Tag = tag + ".Label";
                string hint = title + " " + "XYZ"[i] + (scale ? $"   {min}–{max}" : "");
                var input = SelectionNumber(indices, current, sync, n => read(n, i), (n, v) => write(n, i, v), axis, hint, step, enabled,
                    scale ? min : float.MinValue, scale ? max : float.MaxValue, RefreshAxes, i == first ? titleLabel : null);
                input.Tag = tag;
                input.Padding = new Thickness(3, 0);
                input.FontSize = 11.5;
                input.TextAlignment = Avalonia.Media.TextAlignment.Left;
                inputs[i] = input;
                Avalonia.Automation.AutomationProperties.SetName(input, hint);
                var reason = fixedSize && scale ? FixedSizeReason : PlanarReason;
                if (!enabled) ToolTip.SetTip(axis, reason);
                input.PointerEntered += (_, _) =>
                {
                    var value = input.Text is { Length: > 0 } text ? text : "多值";
                    ToolTip.SetTip(input, enabled ? $"{hint}    {value}\n{NumericExpression.Hint}" : reason);
                };
                return Columns("16,*", axis, input);
            }
            // The first input aligns with the single-value fields (68 + 16).
            var row = Columns("68,*,*,*", heading, Axis(0), Axis(1), Axis(2));
            row.SizeChanged += (_, _) =>
            {
                var width = new GridLength(row.Bounds.Width < 275 ? 52 : 68);
                if (row.ColumnDefinitions[0].Width != width) row.ColumnDefinitions[0].Width = width;
            };
            body.Add(row);
        }
        RowField("位置", "Position", (n, i) => n.Translation[i], (n, i, v) => i switch
        {
            0 => n with { X = v }, 1 => n with { Y = v }, _ => n with { Z = v }
        }, planar ? 5 : 7, .01f);
        RowField("旋转", "Rotation", (n, i) => i == 0 ? n.Pitch : i == 1 ? n.Yaw : n.Roll, (n, i, v) => i switch
        {
            0 => n with { Pitch = v % 360 }, 1 => n with { Yaw = v % 360 }, _ => n with { Roll = v % 360 }
        }, planar ? 2 : 7, .5f);
        RowField("缩放", "Scale", (n, i) => n.Scaling[i], (n, i, value) =>
        {
            var scale = n.Scaling;
            if (value < min || value > max) throw new InvalidDataException($"各轴缩放范围为 {min}–{max}");
            if (view.LinkScale)
            {
                float factor = value / scale[i];
                var next = scale * factor;
                if (Math.Min(next.X, Math.Min(next.Y, next.Z)) < min - .000001f ||
                    Math.Max(next.X, Math.Max(next.Y, next.Z)) > max + .000001f)
                    throw new InvalidDataException($"等比缩放超出 {min}–{max} 范围，请减小幅度或解除锁定");
                // ScaleY and ScaleZ store relative multipliers, so leave both untouched.
                return n with { Scale = i == 0 ? value : n.Scale * factor };
            }
            scale[i] = value;
            return n with { Scale = scale.X, ScaleY = scale.Y / scale.X, ScaleZ = scale.Z / scale.X };
        }, fixedSize ? 0 : 7, .01f, true);
        if (planar || fixedSize)
        {
            var message = Label((indices.Length > 1 ? "部分选中对象有限制。 " : "") +
                (planar ? PlanarReason : "") + (fixedSize ? FixedSizeReason : ""), "B7BBC2", 11);
            message.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
            body.Add(message);
        }
    }
}
