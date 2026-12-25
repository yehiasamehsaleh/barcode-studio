using System.Globalization;
using System.Text;
using BarcodeStudio.Core;

namespace BarcodeStudio.App;

/// <summary>One line in the result list.</summary>
internal sealed class ResultItem(FoundCode code, int number)
{
    public FoundCode Code { get; } = code;

    public bool IsRead => Code.Text is not null;

    public string Title => $"{number}. {(Code.Kind is { } kind ? kind.Name() : "Not readable")}";

    public string Text => Code.Text is null ? "" : ShowHidden(Code.Text);

    public string Note => (IsRead, Code.UsedModel) switch
    {
        (false, _) => "The model sees a code here, but it is too blurred, small or damaged to read.",
        (true, true) => "Read after the model located it.",
        _ => "",
    };

    public string CopyLabel => $"Copy text of code {number}";

    /// <summary>
    /// Text from a code comes from a stranger. Characters that are invisible or change the reading
    /// direction can make a web address look like another one, so they are shown as their code.
    /// </summary>
    internal static string ShowHidden(string text)
    {
        var shown = new StringBuilder();
        foreach (Rune rune in text.EnumerateRunes())
        {
            bool hidden = Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format && rune.Value is not ('\n' or '\r' or '\t');
            shown.Append(hidden ? $"[U+{rune.Value:X4}]" : rune.ToString());
        }
        return shown.ToString();
    }
}
