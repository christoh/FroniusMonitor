using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.VisualTree;
using De.Hochstaetter.HomeAutomationClient.Controls;
using De.Hochstaetter.HomeAutomationClient.Models.Dialogs;
using De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;
using De.Hochstaetter.HomeAutomationClient.Views.Dialogs;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The list of rows the server settings dialog edits one at a time. What a row is called in the list follows what
/// is typed into its editor: Avalonia's default item template reads <see cref="object.ToString"/> once, when the
/// row arrives, and with it a new connection was called "http://" for good, however much URL was typed after.
/// </summary>
[Collection(AvaloniaCollection.Name)]
public sealed class EditableListEditorTests
{
    [Fact]
    public Task A_row_in_the_list_is_called_what_its_editor_says() => HeadlessAvalonia.RunAsync(async () =>
    {
        HeadlessAvalonia.Reset();

        var rows = new EditableList<WebConnectionItemViewModel>(() => new WebConnectionItemViewModel { BaseUrl = "http://" });
        var editor = new EditableListEditor
        {
            Rows = rows,
            EditorTemplate = new FuncDataTemplate<WebConnectionItemViewModel>((_, _) => new TextBox { [!TextBox.TextProperty] = new Binding(nameof(WebConnectionItemViewModel.BaseUrl)) }),
        };

        var window = new Window { Width = 400, Height = 300, Content = editor };
        window.Show();

        rows.AddCommand.Execute(null);
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal("http://", RowText());

        rows.Selected!.BaseUrl = "http://inverter";
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal("http://inverter", RowText());

        // The selected row is the one in the editor.
        Assert.Equal("http://inverter", editor.GetVisualDescendants().OfType<TextBox>().Single().Text);
        window.Close();

        string? RowText() => editor.GetVisualDescendants().OfType<ListBoxItem>().Single().GetVisualDescendants().OfType<TextBlock>().Single().Text;
    });

    [Fact]
    public Task The_server_settings_dialog_names_an_inverter_by_the_url_typed_for_it() => HeadlessAvalonia.RunAsync(async () =>
    {
        HeadlessAvalonia.Reset();

        var dialog = new ServerSettingsDialogViewModel(new DialogParameters());
        dialog.Load(new ServerSettings { Gen24Connections = [new ServerWebConnection { BaseUrl = "http://inverter" }] });
        var view = new ServerSettingsDialogView { DataContext = dialog };
        var window = new Window { Width = 800, Height = 700, Content = view };
        window.Show();
        view.FindControl<TabControl>("SettingsTabs")!.SelectedIndex = 1;
        await HeadlessAvalonia.SettleAsync();

        var list = view.GetVisualDescendants().OfType<EditableListEditor>().Single();
        Assert.Equal("http://inverter", RowText());

        // Typed into the box of the editor, as the user would.
        list.GetVisualDescendants().OfType<TextBox>().First().Text = "http://second-inverter";
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal("http://second-inverter", dialog.Gen24Connections.Items[0].BaseUrl);
        Assert.Equal("http://second-inverter", RowText());
        window.Close();

        string? RowText() => list.GetVisualDescendants().OfType<ListBoxItem>().Single().GetVisualDescendants().OfType<TextBlock>().Single().Text;
    });
}
