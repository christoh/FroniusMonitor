using Avalonia.Controls.Templates;
using De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;

namespace De.Hochstaetter.HomeAutomationClient.Controls;

/// <summary>An <see cref="IEditableList"/> with its Add and Delete, and the selected row in <see cref="EditorTemplate"/>. See the markup.</summary>
public partial class EditableListEditor : UserControl
{
    public static readonly StyledProperty<IEditableList?> RowsProperty = AvaloniaProperty.Register<EditableListEditor, IEditableList?>(nameof(Rows));

    public static readonly StyledProperty<IDataTemplate?> EditorTemplateProperty = AvaloniaProperty.Register<EditableListEditor, IDataTemplate?>(nameof(EditorTemplate));

    public EditableListEditor() => InitializeComponent();

    public IEditableList? Rows
    {
        get => GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    /// <summary>How the selected row is edited.</summary>
    public IDataTemplate? EditorTemplate
    {
        get => GetValue(EditorTemplateProperty);
        set => SetValue(EditorTemplateProperty, value);
    }
}
