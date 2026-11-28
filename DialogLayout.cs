namespace ConnectedDisplayInputSelector;

internal static class DialogLayout
{
    internal static void Apply(Form dialog, TableLayoutPanel content, int logicalWidth)
    {
        var area = Screen.FromRectangle(dialog.Bounds).WorkingArea;
        int frameWidth = dialog.Width - dialog.ClientSize.Width;
        int frameHeight = dialog.Height - dialog.ClientSize.Height;
        int width = Math.Max(1, Math.Min((int)Math.Ceiling(logicalWidth * dialog.DeviceDpi / 96d),
            area.Width - frameWidth - 24));
        content.Width = width;
        foreach (var label in content.Controls.OfType<Label>())
            label.MaximumSize = new Size(Math.Max(1, width - content.Padding.Horizontal - 12), 0);
        content.PerformLayout();
        int height = content.GetPreferredSize(new Size(width, 0)).Height;
        int availableHeight = Math.Max(1, area.Height - frameHeight - 24);
        dialog.MaximumSize = area.Size;
        dialog.MinimumSize = new Size(width + frameWidth, Math.Min(180, availableHeight) + frameHeight);
        dialog.AutoScroll = height > availableHeight;
        dialog.ClientSize = new Size(width, Math.Min(Math.Max(180, height), availableHeight));
    }
}
