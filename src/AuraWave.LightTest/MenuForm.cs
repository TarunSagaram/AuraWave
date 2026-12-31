namespace AuraWave.LightTest;

/// <summary>What opens from the Start menu.</summary>
internal sealed class MenuForm : Form
{
    public MenuForm()
    {
        Text = "AuraWave light test";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 210);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(24), WrapContents = false };
        panel.Controls.Add(Choice("Walk: one light at a time", "walk"));
        panel.Controls.Add(Choice("Hold: one color, 10 minutes", "hold"));
        Controls.Add(panel);
    }

    private Button Choice(string text, string mode)
    {
        var button = new Button { Text = text, Width = 400, Height = 60, Font = new Font("Segoe UI", 12), Margin = new Padding(0, 0, 0, 12) };
        button.Click += (_, _) =>
        {
            if (Program.OpenTest(mode) is not { } form) return;
            Hide();
            form.Show();
        };
        return button;
    }
}
