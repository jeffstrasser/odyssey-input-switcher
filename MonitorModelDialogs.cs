namespace ConnectedDisplayInputSelector;

internal static class MonitorModelDialogs
{
    internal static MonitorModelEntry? Choose(Form owner, IReadOnlyList<MonitorModelEntry> entries)
    {
        var (dialog, content) = Create(owner, "Choose a monitor model");
        using (dialog)
        {
            AddLabel(content, "Choose the exact model printed on your monitor or in its documentation. Applying a mapping does not switch inputs.");
            var manufacturer = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            var model = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            AddField(content, "Manufacturer", manufacturer);
            AddField(content, "Model", model);
            var apply = AddActions(dialog, content, "Use this mapping");
            manufacturer.Items.AddRange(entries.Select(entry => entry.Manufacturer)
                .Distinct(StringComparer.CurrentCultureIgnoreCase).Cast<object>().ToArray());
            manufacturer.SelectedIndexChanged += (_, _) =>
            {
                model.Items.Clear();
                model.Items.AddRange(entries.Where(entry => string.Equals(entry.Manufacturer,
                    manufacturer.SelectedItem as string, StringComparison.CurrentCultureIgnoreCase)).Cast<object>().ToArray());
                apply.Enabled = false;
            };
            model.SelectedIndexChanged += (_, _) => apply.Enabled = model.SelectedIndex >= 0;
            apply.Enabled = false;
            return dialog.ShowDialog(owner) == DialogResult.OK ? model.SelectedItem as MonitorModelEntry : null;
        }
    }

    internal static MonitorModelEntry? NameCustom(Form owner, MonitorProfile profile)
    {
        var (dialog, content) = Create(owner, "Save custom monitor model");
        using (dialog)
        {
            AddLabel(content, "Save these inputs as a reusable local model. This does not change the selected monitor's active inputs.");
            var manufacturer = new TextBox { Dock = DockStyle.Fill, MaxLength = MonitorModelLibrary.NameLength };
            var model = new TextBox { Dock = DockStyle.Fill, MaxLength = MonitorModelLibrary.NameLength };
            AddField(content, "Manufacturer", manufacturer);
            AddField(content, "Model", model);
            var save = AddActions(dialog, content, "Save custom model");
            void UpdateSave() => save.Enabled = !string.IsNullOrWhiteSpace(manufacturer.Text) &&
                !string.IsNullOrWhiteSpace(model.Text);
            manufacturer.TextChanged += (_, _) => UpdateSave();
            model.TextChanged += (_, _) => UpdateSave();
            UpdateSave();
            return dialog.ShowDialog(owner) == DialogResult.OK
                ? new(manufacturer.Text.Trim(), model.Text.Trim(), profile) : null;
        }
    }

    private static (Form, TableLayoutPanel) Create(Form owner, string title)
    {
        var dialog = new Form
        {
            Text = title, Font = owner.Font, Icon = owner.Icon, AutoScaleMode = AutoScaleMode.Dpi,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false
        };
        var content = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(12), ColumnCount = 1 };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        dialog.Controls.Add(content);
        dialog.Load += (_, _) => DialogLayout.Apply(dialog, content, 480);
        dialog.DpiChanged += (_, _) => DialogLayout.Apply(dialog, content, 480);
        return (dialog, content);
    }

    private static void AddLabel(TableLayoutPanel content, string text) =>
        content.Controls.Add(new Label { Text = text, AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false });

    private static void AddField(TableLayoutPanel content, string label, Control field)
    {
        AddLabel(content, label);
        field.AccessibleName = label;
        content.Controls.Add(field);
    }

    private static Button AddActions(Form dialog, TableLayoutPanel content, string action)
    {
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var apply = new Button { AutoSize = true, Text = action, DialogResult = DialogResult.OK };
        var cancel = new Button { AutoSize = true, Text = "Cancel", DialogResult = DialogResult.Cancel };
        actions.Controls.AddRange([apply, cancel]);
        content.Controls.Add(actions);
        dialog.AcceptButton = apply;
        dialog.CancelButton = cancel;
        return apply;
    }
}
