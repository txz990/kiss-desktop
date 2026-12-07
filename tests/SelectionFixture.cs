using System;
using System.Windows.Forms;

/// <summary>
/// 取词测试夹具：一个带选中文字的标准 WinForms TextBox。
/// 编译后运行，再执行 kiss-desktop.exe --capture-test，验证取词链路。
/// </summary>
internal static class SelectionFixture
{
    [STAThread]
    private static void Main()
    {
        Form form = new Form();
        form.Text = "kiss-desktop Capture Fixture";
        form.Width = 640;
        form.Height = 320;
        form.StartPosition = FormStartPosition.CenterScreen;

        TextBox textBox = new TextBox();
        textBox.Multiline = true;
        textBox.Dock = DockStyle.Fill;
        textBox.Text = "Hello capture fixture";
        textBox.Name = "FixtureText";
        form.Controls.Add(textBox);

        Timer timer = new Timer();
        timer.Interval = 500;
        timer.Tick += delegate
        {
            timer.Stop();
            form.Activate();
            textBox.Focus();
            textBox.SelectAll();
        };

        form.Shown += delegate
        {
            textBox.Focus();
            textBox.SelectAll();
            timer.Start();
        };

        Application.Run(form);
    }
}
