using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The fields of a short entry beside each other, each as wide as the others: as many in a row as <see cref="Columns"/> says and the room allows, one under the other on a phone. The entry stops growing where a field would only get longer (a very wide
/// screen), so it reads as one form.
/// </summary>
public sealed class EntryGrid(params IComponent[] fields) : IComponent
{
    /// <summary>The most fields in one row: 1 (rows close together, for <see cref="ScoreField.Row"/>), 2, 3 (the default) or 4.</summary>
    public int Columns { get; init; } = 3;

    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css");
        h.Open(Tag.Div); h.Class("entry-grid"u8); if (Columns <= 1) h.Class("one"u8); else if (Columns == 2) h.Class("two"u8); else if (Columns >= 4) h.Class("four"u8);
        foreach (var field in fields) field.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// A score as a number one can type and a thin slider one can pull, kept in step (<c>EntryFields.js</c>); the arrow keys work in both. Only the number is posted, so without script the field works alone and the slider is not drawn. An empty number is "no score".
/// The label stands above, the slider under the number; as a <see cref="Row"/>, and on a phone always, it is label, slider, number in ONE line. Inside a <see cref="ScoreSet"/> the scores give their average to the field with an <see cref="OwnName"/>.
/// </summary>
/// <param name="name">The name of the number in the post.</param>
/// <param name="labelKey">The text key of the label; <see cref="Label"/> writes words of the data instead.</param>
/// <param name="state">The state of the form.</param>
/// <param name="max">The highest score (the least is 0).</param>
/// <param name="step">The smallest difference one can type (0.1, 1).</param>
/// <param name="start">The score now; null for none.</param>
public sealed class ScoreField(string name, string labelKey, FormState state, decimal max, decimal step, decimal? start) : IComponent
{
    private static readonly Attr Part = Attr.Data("score"), Auto = Attr.Data("score-auto"), Mean = Attr.Data("score-mean");

    /// <summary>The label as words of the data (a person's own category), written encoded; null: the text key.</summary>
    public string? Label { get; init; }

    /// <summary>Label, slider and number stand in one line instead of under each other.</summary>
    public bool Row { get; init; }

    /// <summary>How far one move of the slider goes (null: <paramref name="step"/>): a larger one is easier to hit, the exact number is typed.</summary>
    public decimal? Pull { get; init; }

    /// <summary>The field is the total of its <see cref="ScoreSet"/>: the average of the scores until the person sets it. This is the name of the hidden field that says so (<c>1</c>: set by the person); null: a score like the others.</summary>
    public string? OwnName { get; init; }

    /// <summary>The number alone, without its slider (the total of an entry whose scores have theirs).</summary>
    public bool NumberOnly { get; init; }

    /// <summary>With <see cref="OwnName"/>: the person has set the total.</summary>
    public bool Own { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css"); h.Use("c/EntryFields.js"); h.Use("kit.js");
        var invariant = CultureInfo.InvariantCulture; var id = "f-" + name; var error = state.Error(name);
        var value = state.ValueIn(h.FormId, name, start?.ToString("0.##", invariant) ?? "");
        var at = decimal.TryParse(value, NumberStyles.AllowDecimalPoint, invariant, out var number) ? Math.Clamp(number, 0, max) : 0;
        FieldFrame.Begin(ref h, error); h.Class("score-field"u8); if (Row) h.Class("in-row"u8);
        h.Open(Tag.Div); h.Class("score-head"u8);
        h.Open(Tag.Label); h.Set(Attr.For, id); if (Label is null) h.T(labelKey); else h.Text(Label); h.Close(Tag.Label);
        if (OwnName is not null)
        {
            h.Open(Tag.Span); h.Class("score-mean"u8); h.Set(Mean, ""); if (Own || start is null) h.Flag(Attr.Hidden); h.T("score.average"); h.Close(Tag.Span);
            h.Open(Tag.Button); h.Class("score-own"u8); h.Set(Attr.Type, "button"); h.Set(Auto, ""); h.AttrT(Attr.Title, "score.take_average"); if (!Own) h.Flag(Attr.Hidden);
            h.Open(Tag.Span); h.T("score.own"); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Undo); h.Open(Tag.Span); h.Class("sr-only"u8); h.T("score.take_average"); h.Close(Tag.Span); h.Close(Tag.Button);
            h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, OwnName); h.Set(Attr.Value, Own ? "1" : "0"); h.Close(Tag.Input);
        }
        h.Close(Tag.Div);
        if (!NumberOnly)
        {
            h.Open(Tag.Input); h.Class("rng"u8); PercentClass.Write(ref h, (int)Math.Round(at * 100 / max)); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, max.ToString(invariant)); h.Set(Attr.Step, (Pull ?? step).ToString(invariant)); h.Set(Attr.Value, at.ToString(invariant));
            if (Label is null) h.AttrT(Attr.AriaLabel, labelKey); else h.Set(Attr.AriaLabel, Label); h.Close(Tag.Input);
        }
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, id); h.Set(Attr.NameOf, name); h.Set(Attr.Type, "number"); h.Set(Attr.Inputmode, step == decimal.Truncate(step) ? "numeric" : "decimal"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, max.ToString(invariant)); h.Set(Attr.Step, step.ToString(invariant));
        h.Set(Attr.Value, value); h.Set(Attr.Placeholder, "\u2013"); h.Set(Part, OwnName is null ? "part" : "total"); FieldFrame.Described(ref h, id, null, error); h.Close(Tag.Input);
        FieldFrame.End(ref h, id, null, error);
    }

    /// <summary>The average of the scores that are given, rounded to <paramref name="step"/>; null when none is. The same sum the script shows while one pulls.</summary>
    public static decimal? Average(IEnumerable<decimal?> scores, decimal step)
    {
        decimal sum = 0; var n = 0;
        foreach (var score in scores) if (score is > 0) { sum += score.Value; n++; }
        return n == 0 ? null : Math.Round(sum / n / step, MidpointRounding.AwayFromZero) * step;
    }
}

/// <summary>The room in which scores belong together: the <see cref="ScoreField"/>s in it, wherever they stand, give their average to the one with an <see cref="ScoreField.OwnName"/>, until the person sets that one; the small key beside its label takes the average again.</summary>
public sealed class ScoreSet(params IComponent[] children) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css"); h.Use("c/EntryFields.js");
        h.Open(Tag.BScores); foreach (var child in children) child.Write(ref h); h.Close(Tag.BScores);
    }
}

/// <summary>A few boxes to tick under ONE label (the lists something stands on), as one field of an <see cref="EntryGrid"/>.</summary>
public sealed class EntryChecks(string labelKey, params IComponent[] checks) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css");
        h.Open(Tag.Div); h.Class("field"u8); h.Class("entry-checks"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Span); h.Class("field-label"u8); h.Set(Attr.AriaHidden, "true"); h.T(labelKey); h.Close(Tag.Span);
        foreach (var check in checks) check.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The plate an entry stands on; it ends where its fields would only get longer.</summary>
public sealed class EntryCard(params IComponent[] children) : IComponent
{
    /// <summary>What belongs to the entry but is not seen: the form a key of the <see cref="EntryFoot"/> sends (<see cref="Button.FormId"/>), which cannot stand inside the entry's own.</summary>
    public IComponent? Behind { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css"); h.Use("c/EntryFields.css");
        h.Open(Tag.Div); h.Class("panel-card"u8); h.Class("entry-card"u8); foreach (var child in children) child.Write(ref h);
        if (Behind is not null) { h.Open(Tag.Div); h.Flag(Attr.Hidden); Behind.Write(ref h); h.Close(Tag.Div); }
        h.Close(Tag.Div);
    }
}

/// <summary>The foot of an entry: quiet words (saved by itself, when it was last sent) and the few keys that are not a field; in a narrow column the keys stand under the words.</summary>
public sealed class EntryFoot(IComponent words, params IComponent[] keys) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css");
        h.Open(Tag.Div); h.Class("entry-foot"u8); h.Open(Tag.P); words.Write(ref h); h.Close(Tag.P); foreach (var key in keys) key.Write(ref h); h.Close(Tag.Div);
    }
}
