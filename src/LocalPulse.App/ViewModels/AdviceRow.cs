using LocalPulse.Core.Rules;

namespace LocalPulse.App.ViewModels;

/// <summary>
/// A recommendation card. Mutable evidence so refreshes update the number in place
/// without collapsing an expanded "keep in mind" disclosure (plan 4.6).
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

    public AdviceRow(string id) => Id = id;

    public void UpdateFrom(Recommendation r)
    {
        Title = r.Title;
        Evidence = r.Evidence;
        Action = r.Action;
        Note = r.Note;
    }
}
