using LocalPulse.Core.Rules;

namespace LocalPulse.App.ViewModels;

/// <summary>
/// A recommendation. Mutable so refreshes update the evidence in place without
/// collapsing an expanded disclosure. Shows the rule engine's confidence, the
/// observation window and the verification recipe, which earlier builds dropped.
/// </summary>
public sealed class AdviceRow : ObservableBase
{
    public string Id { get; }

    private string _title = "";
    public string Title { get => _title; set => Set(ref _title, value); }

    private string _evidence = "";
    public string Evidence { get => _evidence; set => Set(ref _evidence, value); }

    private string _action = "";
    public string Action { get => _action; set => Set(ref _action, value); }

    private string _note = "";
    public string Note { get => _note; set => Set(ref _note, value); }

    private string _confidence = "";
    public string Confidence { get => _confidence; set => Set(ref _confidence, value); }

    private string _observed = "";
    public string Observed { get => _observed; set => Set(ref _observed, value); }

    private string _verification = "";
    public string Verification { get => _verification; set => Set(ref _verification, value); }

    public AdviceRow(string id) => Id = id;

    public void UpdateFrom(Recommendation r)
    {
        Title = r.Title;
        Evidence = r.Evidence;
        Action = r.Action;
        Note = r.Note;
        Confidence = string.IsNullOrWhiteSpace(r.Confidence) ? "Not stated" : Capitalize(r.Confidence!);
        Observed = r.ObservationSeconds is { } s ? Format.Duration(s) : "Latest drive reading";
        Verification = r.VerificationRecipe ?? "";
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
