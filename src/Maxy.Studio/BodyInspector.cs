using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    Action? refreshBodyInspector;
    void UpdateBodyInspector() => refreshBodyInspector?.Invoke();

    // Quaternion.CreateFromYawPitchRoll uses Y-X-Z. At a pole preserve orientation by folding roll into yaw.
    static Vector3 BodyAngles(Quaternion q)
    {
        float s = Math.Clamp(2 * (q.W * q.X - q.Y * q.Z), -1, 1);
        bool pole = MathF.Abs(s) > .999999f;
        float yaw = pole ? 2 * MathF.Atan2(q.Y, q.W) :
            MathF.Atan2(2 * (q.W * q.Y + q.X * q.Z), 1 - 2 * (q.X * q.X + q.Y * q.Y));
        float roll = pole ? 0 :
            MathF.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.X * q.X + q.Z * q.Z));
        return new Vector3(MathF.Asin(s), yaw, roll) * (180 / MathF.PI);
    }

    void BodyInspector(Controls fields, IPhysicsDebug physics, Guid node, Func<bool> current)
    {
        int count = physics.BodyCount(node), index = 0;
        if (count > 1) view.TrackBody((node, index));
        var pick = new ComboBox
        {
            ItemsSource = Enumerable.Range(1, count).Select(i => $"刚体 {i}   /   {count}").ToArray(),
            SelectedIndex = 0, MinHeight = 0, Height = 23, FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(5, 0), Background = Ink(Inset), BorderThickness = default, Tag = "Body.Index"
        };
        var state = Label("", Mint, 11);
        state.HorizontalAlignment = HorizontalAlignment.Right;
        var targetLabel = Label("目标", Gray, 12);
        const string targetHint = "选择要观察的物理刚体。切换后下方数据随之更新，上一个刚体的调参还原记录会清除。";
        Help(targetLabel, "目标", targetHint);
        Help(pick, "目标", targetHint);
        Help(state, "刚体状态", "实时显示模拟结果。暂停后可调整允许编辑的刚体位置和线速度。");
        fields.Add(Columns("56,*,68", targetLabel, pick, state));
        var note = Label("", Gray, 11);
        note.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var cells = new TextBox[5, 3];
        var dragLabels = new List<TextBlock>();
        var scrubbing = new Cursor(StandardCursorType.SizeWestEast);
        string[] names = ["位置", "线速度", "旋转", "角速度", "尺寸"];
        string[] units = ["m", "m/s", "°", "rad/s", "m"];
        string[] explanations =
        [
            "刚体在世界空间中的坐标。暂停调节时只移动这个刚体，整组移动请使用上方变换。",
            "刚体每秒沿世界各轴移动的距离。负值表示沿该轴反向运动。暂停时可调整可编辑刚体的速度。",
            "刚体当前的世界姿态，按 X 轴俯仰、Y 轴偏航和 Z 轴翻滚显示。此处只读。",
            "绕各轴旋转的速度，以弧度计。单轴 2π rad/s 表示每秒转一圈。此处只读。",
            "碰撞盒沿自身三轴的完整边长。旋转刚体不会改变这些长度。此处只读。"
        ];
        BodySnapshot? prior = null;
        var doc = view.Scene;
        double time = view.Time, next = 0;
        bool? lastPause = null;
        string? error = null;
        var restore = Btn("还原上次调参", () => { });
        restore.Click += (_, _) =>
        {
            if (prior is { } saved && Write(saved.Position, saved.Velocity)) prior = null;
            RefreshBody();
        };
        restore.Tag = "Body.Restore";
        restore.Padding = new Thickness(4, 0);
        restore.MinHeight = 0;
        restore.Height = 22;
        ToolTip.SetTip(restore, "仅还原当前刚体上次调参。切换目标、步进或继续运行后失效。");
        bool Editable() => current() && paused && view.Time == time && ReferenceEquals(doc, view.Scene)
            && physics.ReadBody(node, index).CanEdit;
        bool Write(Vector3 position, Vector3 velocity)
        {
            if (!Editable()) return false;
            var old = physics.ReadBody(node, index);
            try
            {
                if (old.Position == position && old.Velocity == velocity) return false;
                physics.SetBody(node, index, position, velocity);
                prior = old;
                error = null;
                // The document and simulation clock are unchanged while paused.
                view.ReleaseSession();
                second?.ReleaseSession();
                view.InvalidateVisual();
                second?.InvalidateVisual();
                return true;
            }
            catch (Exception ex) { error = ex.GetBaseException().Message; return false; }
        }
        void Apply(int row, int axis, float value)
        {
            if (!Editable()) return;
            var snapshot = physics.ReadBody(node, index);
            var position = snapshot.Position;
            var velocity = snapshot.Velocity;
            if (row == 0) position[axis] = value;
            else velocity[axis] = value;
            Write(position, velocity);
            RefreshBody();
        }
        string Number(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        Control Cell(int row, int axis, TextBlock? title = null)
        {
            var label = Label("XYZ"[axis].ToString(), axis switch { 0 => "EE8E8A", 1 => "9DCB86", _ => "87B9EF" }, 11);
            label.HorizontalAlignment = HorizontalAlignment.Stretch;
            label.TextAlignment = Avalonia.Media.TextAlignment.Center;
            float Read()
            {
                var snapshot = physics.ReadBody(node, index);
                return (row == 0 ? snapshot.Position : snapshot.Velocity)[axis];
            }
            var input = InspectorInput(() => Number(Read()), value =>
            {
                if (NumericExpression.TryFloat(value, Read(), out var v))
                    Apply(row, axis, v);
                else { error = NumericExpression.Error; RefreshBody(); }
            }, () => row < 2 && Editable());
            input.Tag = $"Body.{row}.{"XYZ"[axis]}";
            input.Padding = new Thickness(3, 0);
            input.FontSize = 11;
            cells[row, axis] = input;
            if (row < 2)
            {
                dragLabels.Add(label);
                float origin = 0, value = 0;
                void Drag(TextBlock target) => Scrub(target, input, row == 0 ? .01f : .05f,
                    () => { origin = value = Read(); },
                    delta => { value = origin + delta; input.Text = Number(value); },
                    cancel =>
                    {
                        if (!cancel) Apply(row, axis, value);
                        RefreshBody();
                    }, "暂停时拖动，松开应用");
                Drag(label);
                if (title != null) { dragLabels.Add(title); Drag(title); }
            }
            Help(label, names[row] + " " + label.Text, explanations[row], units[row]);
            return Columns("14,*", label, input);
        }
        for (int row = 0; row < names.Length; row++)
        {
            var title = Label(names[row], Gray, 12);
            var suffix = Label(" " + units[row], Gray, 11);
            fields.Add(Columns("48,*,*,*,31", title, Cell(row, 0, title), Cell(row, 1), Cell(row, 2), suffix));
            Help(title, names[row], explanations[row], units[row]);
            Help(suffix, names[row], explanations[row], units[row]);
        }
        fields.Add(restore);
        fields.Add(note);
        void RefreshBody()
        {
            if (!current()) return;
            if (time != view.Time || !paused || !ReferenceEquals(doc, view.Scene))
            {
                prior = null;
                error = null;
            }
            doc = view.Scene;
            time = view.Time;
            lastPause = paused;
            var data = physics.ReadBody(node, index);
            bool canEdit = paused && data.CanEdit;
            foreach (var target in dragLabels)
            {
                target.IsEnabled = canEdit;
                target.Cursor = canEdit ? scrubbing : null;
            }
            state.Text = !paused ? "实时" : canEdit ? "暂停可调" : "暂停";
            restore.IsVisible = data.CanEdit;
            restore.IsEnabled = prior.HasValue && canEdit;
            note.Foreground = Ink(error != null ? "FFB588" : Gray);
            note.Text = error ?? (!data.CanEdit ? "该刚体由控制器驱动，仅供观察。" :
                canEdit ? "修改位置和线速度仅作用于此刚体。上方变换会重新摆放整组。" :
                "暂停可调单个刚体。上方变换会重新摆放整组。");
            ReadOnlySpan<Vector3> values = [data.Position, data.Velocity, BodyAngles(data.Rotation), data.AngularVelocity, 2 * data.HalfExtents];
            for (int r = 0; r < values.Length; r++)
                for (int a = 0; a < 3; a++)
                {
                    var input = cells[r, a];
                    input.IsReadOnly = !canEdit || r > 1;
                    input.Focusable = !input.IsReadOnly;
                    input.Text = Number(values[r][a]);
                    ToolTip.SetTip(input, $"{names[r]} {"XYZ"[a]}   {values[r][a]:0.######} {units[r]}" +
                        (input.IsReadOnly ? "" : "\n" + NumericExpression.Hint));
                }
            next = time + .1;
        }
        pick.SelectionChanged += (_, _) =>
        {
            if (pick.SelectedIndex < 0 || !current()) return;
            index = pick.SelectedIndex;
            if (count > 1) view.TrackBody((node, index));
            prior = null;
            error = null;
            RefreshBody();
        };
        refreshBodyInspector = () =>
        {
            if (lastPause != paused || !ReferenceEquals(doc, view.Scene) ||
                (paused ? time != view.Time : view.Time >= next || view.Game?.Result != null && time != view.Time))
                RefreshBody();
        };
        RefreshBody();
    }
}
