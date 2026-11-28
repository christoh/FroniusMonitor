using System.Collections.ObjectModel;

namespace De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;

/// <summary>
/// What <see cref="Controls.EditableListEditor"/> shows, whatever the rows are. The markup binds through this rather
/// than through <see cref="EditableList{T}"/>, because markup cannot name a generic type.
/// </summary>
public interface IEditableList
{
    IEnumerable<IHaveDisplayName> Items { get; }

    IHaveDisplayName? Selected { get; set; }

    IRelayCommand AddCommand { get; }

    IRelayCommand RemoveCommand { get; }
}

/// <summary>
/// A list of rows a dialog edits one at a time: the rows, the one being edited, and Add and Remove. Add puts a new
/// row at the end and selects it; Remove takes the selected row away and selects the one that moved into its place,
/// or the new last one. What differs from one list to the next is the type of row and what a new one starts as,
/// and that is all a dialog says about it.
/// </summary>
/// <param name="create">What a row starts as when the user adds one.</param>
public sealed partial class EditableList<T>(Func<T> create) : ObservableObject, IEditableList where T : class, IHaveDisplayName
{
    public ObservableCollection<T> Items { get; } = [];

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    public partial T? Selected { get; set; }

    IEnumerable<IHaveDisplayName> IEditableList.Items => Items;

    IHaveDisplayName? IEditableList.Selected
    {
        get => Selected;
        set => Selected = (T?)value;
    }

    /// <summary>Replaces every row, and selects the first.</summary>
    public void Load(IEnumerable<T> rows)
    {
        Items.Clear();
        rows.Apply(Items.Add);
        Selected = Items.FirstOrDefault();
    }

    [RelayCommand]
    private void Add()
    {
        var row = create();
        Items.Add(row);
        Selected = row;
    }

    [RelayCommand(CanExecute = nameof(HasSelected))]
    private void Remove()
    {
        if (Selected is not { } row)
        {
            return;
        }

        var index = Items.IndexOf(row);
        Items.Remove(row);
        Selected = Items.Count == 0 ? null : Items[Math.Min(index, Items.Count - 1)];
    }

    private bool HasSelected => Selected != null;
}
