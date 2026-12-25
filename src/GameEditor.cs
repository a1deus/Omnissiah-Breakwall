using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class MainWindow
{
    private readonly Button openGames = new DimmedSettingsButton();
    private readonly List<CustomGame> customGames = new List<CustomGame>();

    private void ConfigureGames(Panel settings)
    {
        StyleAutoButton(openGames);
        openGames.SetBounds(190, 54, 170, 34);
        openGames.Click += (sender, args) =>
        {
            if (busy || SessionNeedsStop || installingUpdate) return;
            using (var dialog = new GamesDialog(customGames) { Icon = Icon })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || !WritePreferences(dialog.Games)) return;
                customGames.Clear();
                customGames.AddRange(dialog.Games);
                UpdateGamesButton();
            }
        };
        settings.Controls.Add(openGames);
        UpdateGamesButton();
    }

    private void UpdateGamesButton()
    {
        int count = customGames.Count(game => game.Enabled);
        openGames.Text = count == 0 ? "Мои игры" : "Мои игры (" + count + ")";
    }

    private sealed class GamesDialog : Form
    {
        private readonly ListBox list = new ListBox {
            BackColor = Surface, ForeColor = Primary, BorderStyle = BorderStyle.FixedSingle,
            HorizontalScrollbar = true, IntegralHeight = false, AccessibleName = "Список игр"
        };
        private readonly CheckBox enabled = new AccentCheckBox { Text = "Включить", AutoSize = true };
        private readonly TextBox name = new TextBox { MaxLength = 80 };
        private readonly TextBox executable = new TextBox();
        private readonly TextBox tcp = new TextBox();
        private readonly TextBox udp = new TextBox();
        private readonly Button apply = new Button();
        private readonly Button remove = new Button();
        private readonly Label feedback = new Label { ForeColor = Color.FromArgb(255, 170, 90) };
        private readonly List<CustomGame> games;
        internal IEnumerable<CustomGame> Games { get { return games; } }

        internal GamesDialog(IEnumerable<CustomGame> saved)
        {
            games = saved.ToList();
            Text = "Мои игры";
            ClientSize = new Size(554, 580);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            BackColor = Background;
            ForeColor = Primary;
            Font = new Font("Segoe UI", 10);

            list.SetBounds(20, 18, 514, 122);
            list.SelectedIndexChanged += (sender, args) => SelectGame();
            Controls.Add(list);
            AddButton(new Button(), "Новая игра", 20, 151, 145, (sender, args) =>
            {
                if (list.SelectedIndex < 0) SelectGame();
                else list.ClearSelected();
                name.Focus();
            });
            AddButton(remove, "Удалить", 174, 151, 110, RemoveGame);
            enabled.SetBounds(408, 157, 120, 24);
            Controls.Add(enabled);

            AddField("Название игры", name, 204, 514);
            AddField("Исполняемый файл", executable, 269, 384);
            AddButton(new Button(), "Выбрать EXE", 414, 293, 120, Browse);
            AddField("Порты TCP", tcp, 334, 247);
            AddField("Порты UDP", udp, 334, 247, 287);
            var hint = new Label {
                Text = "Порты сервера через запятую, например 443, 27015-27020.\nМожно оставить одно поле пустым. Фильтр сверяет имя EXE.",
                ForeColor = Secondary, Font = new Font("Segoe UI", 9)
            };
            hint.SetBounds(20, 393, 514, 46);
            Controls.Add(hint);
            feedback.SetBounds(20, 445, 514, 53);
            Controls.Add(feedback);

            AddButton(apply, "Добавить игру", 20, 518, 175, ApplyGame);
            var save = new Button();
            AddButton(save, "Сохранить", 278, 518, 125, SaveGames);
            var cancel = new Button { DialogResult = DialogResult.Cancel };
            AddButton(cancel, "Отмена", 412, 518, 122, null);
            CancelButton = cancel;
            AcceptButton = apply;
            RefreshList(games.Count == 0 ? -1 : 0);
        }

        private void AddField(string caption, TextBox input, int top, int width, int left = 20)
        {
            var label = new Label { Text = caption, ForeColor = Secondary };
            label.SetBounds(left, top, width, 23);
            Controls.Add(label);
            input.AccessibleName = caption;
            input.BackColor = Field;
            input.ForeColor = Primary;
            input.BorderStyle = BorderStyle.FixedSingle;
            input.SetBounds(left, top + 25, width, 28);
            Controls.Add(input);
        }

        private void AddButton(Button button, string text, int left, int top, int width, EventHandler onClick)
        {
            StyleAutoButton(button);
            button.Text = text;
            button.SetBounds(left, top, width, 36);
            if (onClick != null) button.Click += onClick;
            Controls.Add(button);
        }

        private void RefreshList(int index)
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var game in games)
                list.Items.Add((game.Enabled ? "Вкл.  " : "Выкл.  ") + game.Name + "   ·   " + game.Executable);
            list.SelectedIndex = index;
            list.EndUpdate();
            if (index < 0) SelectGame();
        }

        private void SelectGame()
        {
            var game = list.SelectedIndex < 0 ? null : games[list.SelectedIndex];
            name.Text = game == null ? "" : game.Name;
            executable.Text = game == null ? "" : game.Executable;
            tcp.Text = game == null ? "" : game.Tcp;
            udp.Text = game == null ? "" : game.Udp;
            enabled.Checked = game == null || game.Enabled;
            remove.Enabled = game != null;
            apply.Text = game == null ? "Добавить игру" : "Применить";
            feedback.Text = "";
        }

        private void Browse(object sender, EventArgs args)
        {
            using (var picker = new OpenFileDialog {
                Filter = "Исполняемые файлы (*.exe)|*.exe", CheckFileExists = true, RestoreDirectory = true,
                Title = "Выберите исполняемый файл игры"
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                executable.Text = Path.GetFileName(picker.FileName);
                if (name.Text.Trim().Length == 0) name.Text = Path.GetFileNameWithoutExtension(picker.FileName);
            }
        }

        private bool StoreGame()
        {
            try
            {
                var game = new CustomGame(name.Text, executable.Text, tcp.Text, udp.Text, enabled.Checked);
                int index = list.SelectedIndex;
                if (games.Where((item, i) => i != index).Any(item =>
                    string.Equals(item.Executable, game.Executable, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("Этот EXE уже добавлен. Выберите его в списке, чтобы изменить порты.");
                if (index == -1)
                {
                    index = games.Count;
                    games.Add(game);
                }
                else games[index] = game;
                RefreshList(index);
                return true;
            }
            catch (ArgumentException error)
            {
                feedback.Text = error.Message;
                return false;
            }
        }

        private void ApplyGame(object sender, EventArgs args)
        {
            if (StoreGame()) feedback.Text = "Нажмите «Сохранить», чтобы записать изменения.";
        }

        private void SaveGames(object sender, EventArgs args)
        {
            bool hasDraft = list.SelectedIndex >= 0 || name.Text.Length != 0 || executable.Text.Length != 0 ||
                tcp.Text.Length != 0 || udp.Text.Length != 0;
            if (hasDraft && !StoreGame()) return;
            DialogResult = DialogResult.OK;
        }

        private void RemoveGame(object sender, EventArgs args)
        {
            int index = list.SelectedIndex;
            if (index < 0) return;
            games.RemoveAt(index);
            RefreshList(Math.Min(index, games.Count - 1));
        }
    }
}
