using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KissDesktop
{
    /// <summary>
    /// 设置页：引擎、目标语言、热键（录制 + 占用检测）、自启动、自动朗读、测试。
    /// 打开期间全局热键会被主程序暂停，关闭后自动恢复。
    /// </summary>
    public sealed class SettingsForm : Form
    {
        private sealed class Option
        {
            public readonly string Value;
            public readonly string Text;
            public Option(string value, string text)
            {
                Value = value;
                Text = text;
            }
            public override string ToString()
            {
                return Text;
            }
        }

        private readonly AppConfig _draft;
        private readonly Hotkey _originalHotkey;
        private readonly Func<Hotkey, bool> _testHotkey;
        private readonly Action<AppConfig> _saveConfig;

        private readonly Panel _content;
        private readonly Panel _buttonPanel;
        private readonly GroupBox _engineBox;
        private readonly GroupBox _langBox;
        private readonly GroupBox _hotkeyBox;
        private readonly GroupBox _generalBox;
        private readonly GroupBox _testBox;
        private readonly Panel _customPanel;

        private readonly ComboBox _engineCombo;
        private readonly Label _engineHint;
        private readonly TextBox _urlBox;
        private readonly TextBox _keyBox;
        private readonly TextBox _modelBox;
        private readonly CheckBox _showKey;
        private readonly ComboBox _langCombo;
        private readonly TextBox _hotkeyText;
        private readonly Button _recordButton;
        private readonly Label _hotkeyHint;
        private readonly CheckBox _autoLaunch;
        private readonly CheckBox _autoSpeak;
        private readonly Label _generalHint;
        private readonly TextBox _testInput;
        private readonly Button _testButton;
        private readonly Label _testResult;
        private readonly Button _saveButton;
        private readonly Button _cancelButton;

        private Hotkey _recordedHotkey;
        private bool _recording;
        private bool _testing;
        private bool _relayouting;

        public SettingsForm(AppConfig config, Func<Hotkey, bool> testHotkey, Action<AppConfig> saveConfig)
        {
            _draft = config.Clone();
            _originalHotkey = config.Hotkey == null ? new Hotkey() : config.Hotkey.Clone();
            _recordedHotkey = _originalHotkey.Clone();
            _testHotkey = testHotkey;
            _saveConfig = saveConfig;

            Text = "kiss-desktop 设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.UiFont(9f, FontStyle.Regular);
            KeyPreview = true;
            Icon = null;

            int width = S(648);
            Screen primary = Screen.PrimaryScreen;
            if (primary == null && Screen.AllScreens.Length > 0) primary = Screen.AllScreens[0];
            Rectangle area = primary != null ? primary.WorkingArea : new Rectangle(0, 0, 1280, 800);
            int height = Math.Min(S(700), area.Height - S(40));
            ClientSize = new Size(width, height);

            _buttonPanel = new Panel();
            _buttonPanel.Dock = DockStyle.Bottom;
            _buttonPanel.Height = S(52);
            _buttonPanel.BackColor = Color.White;

            _content = new Panel();
            _content.Dock = DockStyle.Fill;
            _content.AutoScroll = true;
            _content.BackColor = Color.White;
            Controls.Add(_content);
            Controls.Add(_buttonPanel);

            _saveButton = new Button();
            _saveButton.Text = "保存";
            _saveButton.Size = new Size(S(88), S(30));
            _saveButton.FlatStyle = FlatStyle.Flat;
            _saveButton.FlatAppearance.BorderSize = 0;
            _saveButton.BackColor = Theme.Teal;
            _saveButton.ForeColor = Color.White;
            _saveButton.UseVisualStyleBackColor = false;
            _saveButton.Click += SaveClicked;
            _buttonPanel.Controls.Add(_saveButton);

            _cancelButton = new Button();
            _cancelButton.Text = "取消";
            _cancelButton.Size = new Size(S(88), S(30));
            _cancelButton.FlatStyle = FlatStyle.System;
            _cancelButton.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            _buttonPanel.Controls.Add(_cancelButton);
            _buttonPanel.Resize += delegate { PlaceDialogButtons(); };

            // ── 引擎 ──────────────────────────────────────────────────────
            _engineBox = MakeGroup("翻译引擎");
            Label engineLabel = MakeLabel("引擎", 12, 28);
            engineLabel.AutoSize = true;
            _engineCombo = new ComboBox();
            _engineCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _engineCombo.Font = Theme.UiFont(9f, FontStyle.Regular);
            _engineCombo.Items.Add(new Option("google", "Google 翻译（免费，默认）"));
            _engineCombo.Items.Add(new Option("mymemory", "MyMemory（免费备用）"));
            _engineCombo.Items.Add(new Option("custom", "自定义接口（OpenAI 兼容）"));
            _engineCombo.SelectedIndexChanged += delegate { OnEngineChanged(); };
            _engineBox.Controls.Add(engineLabel);
            _engineBox.Controls.Add(_engineCombo);

            _engineHint = MakeLabel("", 70, 58);
            _engineHint.Height = S(34);
            _engineBox.Controls.Add(_engineHint);

            _customPanel = new Panel();
            _customPanel.Visible = false;
            _engineBox.Controls.Add(_customPanel);

            Label urlLabel = MakeLabel("接口 URL", 0, 4);
            urlLabel.Width = S(64);
            _urlBox = MakeTextBox();
            Label keyLabel = MakeLabel("API Key", 0, 36);
            keyLabel.Width = S(64);
            _keyBox = MakeTextBox();
            _keyBox.UseSystemPasswordChar = true;
            _showKey = new CheckBox();
            _showKey.Text = "显示";
            _showKey.AutoSize = true;
            _showKey.Font = Theme.UiFont(8.5f, FontStyle.Regular);
            _showKey.CheckedChanged += delegate { _keyBox.UseSystemPasswordChar = !_showKey.Checked; };
            Label modelLabel = MakeLabel("模型", 0, 68);
            modelLabel.Width = S(64);
            _modelBox = MakeTextBox();

            _customPanel.Controls.Add(urlLabel);
            _customPanel.Controls.Add(_urlBox);
            _customPanel.Controls.Add(keyLabel);
            _customPanel.Controls.Add(_keyBox);
            _customPanel.Controls.Add(_showKey);
            _customPanel.Controls.Add(modelLabel);
            _customPanel.Controls.Add(_modelBox);

            // ── 语言 ──────────────────────────────────────────────────────
            _langBox = MakeGroup("语言");
            Label langLabel = MakeLabel("目标语言", 12, 28);
            langLabel.AutoSize = true;
            _langCombo = new ComboBox();
            _langCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _langCombo.Font = Theme.UiFont(9f, FontStyle.Regular);
            _langCombo.Items.Add(new Option("auto", "自动（中文→英文，其它→中文）"));
            _langCombo.Items.Add(new Option("zh-CN", "中文"));
            _langCombo.Items.Add(new Option("en", "English"));
            _langCombo.Items.Add(new Option("ja", "日本語"));
            _langCombo.Items.Add(new Option("ko", "한국어"));
            _langCombo.Items.Add(new Option("fr", "Français"));
            _langCombo.Items.Add(new Option("de", "Deutsch"));
            _langCombo.Items.Add(new Option("es", "Español"));
            _langCombo.Items.Add(new Option("ru", "Русский"));
            _langBox.Controls.Add(langLabel);
            _langBox.Controls.Add(_langCombo);

            // ── 热键 ──────────────────────────────────────────────────────
            _hotkeyBox = MakeGroup("取词热键");
            Label hotkeyLabel = MakeLabel("当前热键", 12, 28);
            hotkeyLabel.AutoSize = true;
            _hotkeyText = MakeTextBox();
            _hotkeyText.ReadOnly = true;
            _hotkeyText.TabStop = false;
            _recordButton = new Button();
            _recordButton.Text = "录制";
            _recordButton.Size = new Size(S(82), S(26));
            _recordButton.FlatStyle = FlatStyle.System;
            _recordButton.Click += RecordClicked;
            _hotkeyHint = MakeLabel("", 90, 60);
            _hotkeyHint.Height = S(32);
            _hotkeyBox.Controls.Add(hotkeyLabel);
            _hotkeyBox.Controls.Add(_hotkeyText);
            _hotkeyBox.Controls.Add(_recordButton);
            _hotkeyBox.Controls.Add(_hotkeyHint);

            // ── 常规 ──────────────────────────────────────────────────────
            _generalBox = MakeGroup("常规");
            _autoLaunch = new CheckBox();
            _autoLaunch.Text = "开机自动启动";
            _autoLaunch.AutoSize = true;
            _autoLaunch.Font = Theme.UiFont(9f, FontStyle.Regular);
            _autoSpeak = new CheckBox();
            _autoSpeak.Text = "翻译完成后自动朗读原文";
            _autoSpeak.AutoSize = true;
            _autoSpeak.Font = Theme.UiFont(9f, FontStyle.Regular);
            _generalHint = MakeLabel(
                "取词顺序：UIA → 控件消息 → 模拟复制。以管理员身份运行的程序，需要本程序同样以管理员身份运行。",
                12, 80);
            _generalHint.Height = S(44);
            _generalHint.ForeColor = Theme.Secondary;
            _generalBox.Controls.Add(_autoLaunch);
            _generalBox.Controls.Add(_autoSpeak);
            _generalBox.Controls.Add(_generalHint);

            // ── 测试 ──────────────────────────────────────────────────────
            _testBox = MakeGroup("测试");
            _testInput = new TextBox();
            _testInput.Font = Theme.UiFont(9f, FontStyle.Regular);
            _testInput.Text = "Hello world";
            _testButton = new Button();
            _testButton.Text = "测试翻译";
            _testButton.Size = new Size(S(92), S(26));
            _testButton.FlatStyle = FlatStyle.System;
            _testButton.Click += TestClicked;
            _testResult = MakeLabel("", 12, 62);
            _testResult.Height = S(52);
            _testResult.ForeColor = Theme.Secondary;
            _testResult.Text = "翻译结果会显示在这里";
            _testBox.Controls.Add(_testInput);
            _testBox.Controls.Add(_testButton);
            _testBox.Controls.Add(_testResult);

            _content.Controls.Add(_engineBox);
            _content.Controls.Add(_langBox);
            _content.Controls.Add(_hotkeyBox);
            _content.Controls.Add(_generalBox);
            _content.Controls.Add(_testBox);
            // 所有子控件就绪后再订阅 Resize，避免构造期间 Relayout 访问空字段
            _content.Resize += delegate
            {
                if (!_relayouting) Relayout();
            };

            KeyDown += OnFormKeyDown;
            FormClosed += delegate { StopRecording(); };

            LoadDraft();
            PlaceDialogButtons();
            Relayout();
        }

        public void SetIcon(Icon icon)
        {
            Icon = icon;
        }

        private void LoadDraft()
        {
            SelectOption(_engineCombo, _draft.Engine == null ? "google" : _draft.Engine.Type);
            _urlBox.Text = _draft.Engine == null ? "" : _draft.Engine.Url;
            _keyBox.Text = _draft.Engine == null ? "" : _draft.Engine.Key;
            _modelBox.Text = _draft.Engine == null ? "" : _draft.Engine.Model;
            SelectOption(_langCombo, _draft.TargetLang);
            _autoLaunch.Checked = _draft.AutoLaunch;
            _autoSpeak.Checked = _draft.AutoSpeak;
            _hotkeyText.Text = _originalHotkey.Display;
            _hotkeyHint.ForeColor = Theme.Secondary;
            _hotkeyHint.Text = "点击「录制」后按下组合键；必须包含 Ctrl / Alt / Shift 之一。";
            OnEngineChanged();
        }

        private static void SelectOption(ComboBox combo, string value)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                Option option = combo.Items[i] as Option;
                if (option != null && option.Value == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private void OnEngineChanged()
        {
            Option option = _engineCombo.SelectedItem as Option;
            string type = option == null ? "google" : option.Value;
            _customPanel.Visible = type == "custom";

            if (type == "google")
                _engineHint.Text = "Google 免费接口；请求失败时会自动尝试 MyMemory 备用。国内可能需要代理。";
            else if (type == "mymemory")
                _engineHint.Text = "免费备用接口：单次最多 500 字符，有每日额度，适合短文本。";
            else
                _engineHint.Text = "填写任意 OpenAI 兼容端点（URL 通常以 /v1/chat/completions 结尾）。";

            Relayout();
        }

        private void Relayout()
        {
            if (_relayouting) return;
            if (_engineBox == null || _langBox == null || _hotkeyBox == null
                || _generalBox == null || _testBox == null || _customPanel == null)
                return;
            _relayouting = true;
            try
            {
                int gap = S(12);
                int margin = S(12);
                // 用窗体宽度而不是 _content.ClientSize.Width：后者在 Dock 完成前可能是旧值，
                // 会把控件算得比窗口还宽，右侧内容被裁掉。
                int width = Math.Max(S(520), ClientSize.Width - S(44));
                int inner = width - S(24);
                int y = margin;

                _engineBox.SetBounds(margin, y, width, S(_customPanel.Visible ? 240 : 108));
                y += _engineBox.Height + gap;
                _langBox.SetBounds(margin, y, width, S(64));
                y += _langBox.Height + gap;
                _hotkeyBox.SetBounds(margin, y, width, S(100));
                y += _hotkeyBox.Height + gap;
                _generalBox.SetBounds(margin, y, width, S(136));
                y += _generalBox.Height + gap;
                _testBox.SetBounds(margin, y, width, S(132));
                y += _testBox.Height + margin;

                _content.AutoScrollMinSize = new Size(0, y);

                // 引擎
                _engineCombo.SetBounds(S(70), S(22), S(360), S(26));
                _engineHint.SetBounds(S(70), S(54), Math.Max(S(200), inner - S(70)), S(40));
                _customPanel.SetBounds(S(12), S(90), inner, S(140));
                int cpWidth = _customPanel.Width;
                _urlBox.SetBounds(S(72), 0, Math.Max(S(160), cpWidth - S(72)), S(26));
                _keyBox.SetBounds(S(72), S(32), Math.Max(S(120), cpWidth - S(72) - S(66)), S(26));
                _showKey.SetBounds(Math.Max(S(120), cpWidth - S(60)), S(36), S(56), S(20));
                _modelBox.SetBounds(S(72), S(64), Math.Max(S(160), cpWidth - S(72)), S(26));

                // 语言
                _langCombo.SetBounds(S(90), S(22), S(380), S(26));

                // 热键
                _hotkeyText.SetBounds(S(90), S(22), S(240), S(26));
                _recordButton.SetBounds(S(340), S(21), S(82), S(26));
                _hotkeyHint.SetBounds(S(90), S(58), Math.Max(S(200), inner - S(90)), S(34));

                // 常规
                _autoLaunch.SetBounds(S(12), S(24), S(260), S(22));
                _autoSpeak.SetBounds(S(12), S(50), S(320), S(22));
                _generalHint.SetBounds(S(12), S(80), Math.Max(S(200), inner - S(24)), S(44));

                // 测试
                _testInput.SetBounds(S(12), S(24), Math.Max(S(120), inner - S(130)), S(26));
                _testButton.SetBounds(Math.Max(S(160), inner - S(104)), S(23), S(92), S(26));
                _testResult.SetBounds(S(12), S(60), Math.Max(S(200), inner - S(24)), S(52));
            }
            finally
            {
                _relayouting = false;
            }
        }

        private void PlaceDialogButtons()
        {
            int y = (_buttonPanel.ClientSize.Height - _saveButton.Height) / 2;
            _saveButton.Location = new Point(_buttonPanel.ClientSize.Width - S(24) - _saveButton.Width, y);
            _cancelButton.Location = new Point(_saveButton.Left - S(10) - _cancelButton.Width, y);
        }

        private void RecordClicked(object sender, EventArgs e)
        {
            if (_recording)
            {
                StopRecording();
                return;
            }
            _recording = true;
            _recordButton.Text = "取消录制";
            _hotkeyText.Text = "请按下组合键…（Esc 取消）";
            _hotkeyText.ForeColor = Theme.Teal;
            _hotkeyHint.ForeColor = Theme.Secondary;
            _hotkeyHint.Text = "请按一个带修饰键的组合；只按修饰键不会生效。";
            _hotkeyText.Focus();
        }

        private void StopRecording()
        {
            if (!_recording) return;
            _recording = false;
            _recordButton.Text = "录制";
            _hotkeyText.ForeColor = Theme.Text;
            _hotkeyText.Text = (_recordedHotkey ?? _originalHotkey).Display;
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (!_recording) return;
            e.SuppressKeyPress = true;
            e.Handled = true;

            if (e.KeyCode == Keys.Escape)
            {
                CancelRecording();
                return;
            }

            Hotkey hotkey = Hotkey.FromKeyEvent(e);
            if (hotkey == null)
            {
                _hotkeyHint.ForeColor = Theme.Secondary;
                _hotkeyHint.Text = "请再按一个主键（字母 / 数字 / F1–F12 等）。";
                return;
            }
            AcceptRecorded(hotkey);
        }

        /// <summary>
        /// Alt+字母、F 键、Tab 这类组合键会走 ProcessCmdKey 而不是 KeyDown，
        /// 必须在这里也拦一次，否则录制不到 Alt+D 这类常用热键。
        /// </summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_recording)
            {
                Keys key = keyData & Keys.KeyCode;
                if (key == Keys.Escape)
                {
                    CancelRecording();
                    return true;
                }
                if (key != Keys.None && !Hotkey.IsModifierKey(key))
                {
                    bool ctrl = (keyData & Keys.Control) != 0;
                    bool alt = (keyData & Keys.Alt) != 0;
                    bool shift = (keyData & Keys.Shift) != 0;
                    AcceptRecorded(new Hotkey(ctrl, alt, shift, (int)key));
                    return true;
                }
                _hotkeyHint.ForeColor = Theme.Secondary;
                _hotkeyHint.Text = "请再按一个主键（字母 / 数字 / F1–F12 等）。";
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void AcceptRecorded(Hotkey hotkey)
        {
            string error;
            if (!hotkey.Validate(out error))
            {
                StopRecording();
                ShowHotkeyError(error);
                return;
            }

            _recordedHotkey = hotkey;
            StopRecording();
            _hotkeyText.Text = hotkey.Display;
            _hotkeyHint.ForeColor = Theme.Secondary;
            _hotkeyHint.Text = "点击「保存」后生效。";
        }

        private void CancelRecording()
        {
            StopRecording();
            _hotkeyHint.ForeColor = Theme.Secondary;
            _hotkeyHint.Text = "已取消录制。";
        }

        private void SaveClicked(object sender, EventArgs e)
        {
            AppConfig next = ReadForm();

            if (next.Engine.Type == "custom")
            {
                if (string.IsNullOrEmpty(next.Engine.Url))
                {
                    MessageBox.Show(this, "请填写接口 URL。", "kiss-desktop",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _urlBox.Focus();
                    return;
                }
                if (string.IsNullOrEmpty(next.Engine.Model))
                {
                    MessageBox.Show(this, "请填写模型名。", "kiss-desktop",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _modelBox.Focus();
                    return;
                }
            }

            string error;
            if (!next.Hotkey.Validate(out error))
            {
                ShowHotkeyError(error);
                return;
            }

            bool hotkeyChanged = !SameHotkey(next.Hotkey, _originalHotkey);
            if (hotkeyChanged && _testHotkey != null && !_testHotkey(next.Hotkey))
            {
                ShowHotkeyError("这个组合键已被其他程序占用，请换一个。");
                return;
            }

            try
            {
                if (_saveConfig != null) _saveConfig(next);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存失败：" + ex.Message, "kiss-desktop",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        private AppConfig ReadForm()
        {
            AppConfig cfg = _draft.Clone();

            Option engine = _engineCombo.SelectedItem as Option;
            cfg.Engine.Type = engine == null ? "google" : engine.Value;
            cfg.Engine.Url = _urlBox.Text.Trim();
            cfg.Engine.Key = _keyBox.Text.Trim();
            cfg.Engine.Model = _modelBox.Text.Trim();

            Option lang = _langCombo.SelectedItem as Option;
            cfg.TargetLang = lang == null ? "auto" : lang.Value;
            cfg.AutoLaunch = _autoLaunch.Checked;
            cfg.AutoSpeak = _autoSpeak.Checked;
            cfg.Hotkey = (_recordedHotkey ?? _originalHotkey).Clone();
            return cfg;
        }

        private static bool SameHotkey(Hotkey a, Hotkey b)
        {
            if (a == null || b == null) return a == b;
            return a.Ctrl == b.Ctrl && a.Alt == b.Alt && a.Shift == b.Shift && a.Key == b.Key;
        }

        private async void TestClicked(object sender, EventArgs e)
        {
            if (_testing) return;
            _testing = true;
            _testButton.Enabled = false;
            _testResult.ForeColor = Theme.Secondary;
            _testResult.Text = "翻译中…";

            try
            {
                AppConfig temp = ReadForm();
                using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                {
                    TranslationResult result = await Translator.TranslateAsync(
                        _testInput.Text, temp, cts.Token);
                    if (IsDisposed) return;
                    if (!string.IsNullOrEmpty(result.Error))
                    {
                        _testResult.ForeColor = Theme.Error;
                        _testResult.Text = result.Error;
                    }
                    else
                    {
                        _testResult.ForeColor = Theme.Text;
                        _testResult.Text = result.Text;
                    }
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _testResult.ForeColor = Theme.Error;
                    _testResult.Text = ex.Message;
                }
            }
            finally
            {
                _testing = false;
                if (!IsDisposed) _testButton.Enabled = true;
            }
        }

        private void ShowHotkeyError(string message)
        {
            _hotkeyHint.ForeColor = Theme.Error;
            _hotkeyHint.Text = message;
        }

        private GroupBox MakeGroup(string text)
        {
            GroupBox box = new GroupBox();
            box.Text = text;
            box.Font = Theme.UiFont(9f, FontStyle.Bold);
            box.ForeColor = Theme.Text;
            box.BackColor = Color.White;
            return box;
        }

        private Label MakeLabel(string text, int x, int y)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = false;
            label.UseMnemonic = false;
            // 关键：标签默认是有白底的，宽 200 + 盖在下拉框/输入框上会形成「白块」。
            // 透明背景 + 小标签 AutoSize 后，控件文字才能完整显示。
            label.BackColor = Color.Transparent;
            label.Font = Theme.UiFont(9f, FontStyle.Regular);
            label.ForeColor = Theme.Text;
            label.Location = new Point(S(x), S(y));
            label.Height = S(20);
            label.Width = S(200);
            return label;
        }

        private TextBox MakeTextBox()
        {
            TextBox box = new TextBox();
            box.Font = Theme.UiFont(9f, FontStyle.Regular);
            box.BorderStyle = BorderStyle.FixedSingle;
            return box;
        }

        private int S(int px)
        {
            return (int)Math.Round(px * Theme.Scale);
        }
    }
}
