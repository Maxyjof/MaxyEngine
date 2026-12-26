using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;

namespace Maxy.Studio;

/// <summary>Stable relative origin while a settings dialog repeatedly validates its draft.</summary>
internal sealed class DraftNumber
{
    readonly TextBox input;
    readonly bool integer;
    float baseline;

    public DraftNumber(TextBox field, bool integer = true)
    {
        input = field;
        this.integer = integer;
        input.GotFocus += (_, _) =>
        {
            // A label drag may have changed the displayed literal while unfocused.
            if (float.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var literal)
                && float.IsFinite(literal) && (!integer || literal == MathF.Truncate(literal))) baseline = literal;
        };
        input.LostFocus += (_, _) => Commit();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Commit();
            if (e.Key == Key.Escape && input.Text != Format(baseline))
            {
                Reset(baseline);
                e.Handled = true;
            }
        };
    }

    static string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    public void Reset(float value)
    {
        baseline = value;
        input.Text = Format(value);
    }

    void Commit()
    {
        if (integer)
        {
            if (TryInt(out var value)) Reset(value);
        }
        else if (TryFloat(out var value)) Reset(value);
    }

    public bool TryInt(out int value) => NumericExpression.TryInt(input.Text, (int)baseline, out value);
    public bool TryFloat(out float value) => NumericExpression.TryFloat(input.Text, baseline, out value);
}
