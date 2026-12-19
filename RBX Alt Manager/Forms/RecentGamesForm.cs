using RBX_Alt_Manager.Classes;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Forms
{
    public partial class RecentGamesForm : Form
    {
        public event EventHandler<GameArgs> RecentGameSelected;

        public RecentGamesForm()
        {
            InitializeComponent();
            this.Rescale();

            AccountManager.Instance.RecentGameAdded += Instance_RecentGameAdded;
            TopMost = false; KeyPreview = true; Text = "Recent games";
            // clicking anywhere else closes it;
            // the click that opened it can hand focus back to the main window, so the first moment does not count
            Deactivate += (s, e) => { if (Environment.TickCount - shownAt > 400) Hide(); else BeginInvoke((Action)(() => { if (Visible) Activate(); })); };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Hide(); };
            // once the mouse has been inside, leaving closes it; polled, because leaving via a game tile skips MouseLeave
            bool entered = false; var watch = new Timer { Interval = 150 };
            watch.Tick += (s, e) => { if (Bounds.Contains(Cursor.Position)) entered = true; else if (entered) Hide(); };
            VisibleChanged += (s, e) => { entered = false; watch.Enabled = Visible; };
            // a popup needs an edge: 1 px frame, a title and a drop shadow
            Padding = new Padding(1);
            var title = new Label { Text = "Recent games", Dock = DockStyle.Top, Height = AccountManager.S(34), Padding = new Padding(AccountManager.S(10), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft, Font = AccountManager.FontBold, ForeColor = AccountManager.Pal.Text, BackColor = Color.Transparent };
            Controls.Add(title); title.SendToBack();
            Paint += (s, e) => { using (var p = new Pen(AccountManager.Pal.Line)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); };
        }

        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } } // CS_DROPSHADOW

        private int shownAt;

        public void ShowForm()
        {
            shownAt = Environment.TickCount;
            PlaceAtCursor();
            Show(AccountManager.Instance);
            Activate();
        }

        // next to the mouse, but fully on the screen
        private void PlaceAtCursor()
        {
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(Math.Max(area.Left, Math.Min(Cursor.Position.X - 2, area.Right - Width)), Math.Max(area.Top, Math.Min(Cursor.Position.Y - 2, area.Bottom - Height)));
        }

        public void LoadGames(List<Game> Games)
        {
            for (int i = Games.Count - 1; i >= 0; i--) //            foreach (Game game in Games)
                AddGameControl(Games[i]);
        }

        private void AddGameControl(Game Game)
        {
            GameControl RControl = new GameControl(Game);

            RControl.Selected += RControl_Selected;
            RControl.Exited += (s, e) => Hide();

            GamesPanel.Controls.Add(RControl);
        }

        private void Instance_RecentGameAdded(object sender, GameArgs e)
        {
            GamesPanel.Controls.Clear();

            AddGameControl(e.Game);

            for (int i = AccountManager.RecentGames.Count - 2; i >= 0; i--)
                AddGameControl(AccountManager.RecentGames[i]);
        }

        private void RControl_Selected(object sender, GameArgs e)
        {
            RecentGameSelected?.Invoke(this, new GameArgs(e.Game));

            Hide();
        }

        private void GamesPanel_MouseLeave(object sender, EventArgs e)
        {
            if (!ClientRectangle.Contains(PointToClient(Cursor.Position)))
                Hide();
        }

        private void RecentGamesForm_FormClosing(object sender, FormClosingEventArgs e) { if (e.CloseReason != CloseReason.UserClosing) return; e.Cancel = true; Hide(); } // app exit and self-update must still close it; otherwise hide and reuse

        private void RecentGamesForm_Shown(object sender, EventArgs e) => PlaceAtCursor();

        #region Themes

        public void ApplyTheme()
        {
            BackColor = ThemeEditor.FormsBackground.DarkenOrBrighten(0.12f);
            ForeColor = ThemeEditor.FormsForeground;

            ApplyTheme(Controls);
        }

        public void ApplyTheme(Control.ControlCollection _Controls)
        {
            foreach (Control control in _Controls)
            {
                if (control is Button || control is CheckBox)
                {
                    if (control is Button)
                    {
                        Button b = control as Button;
                        b.FlatStyle = ThemeEditor.ButtonStyle;
                        b.FlatAppearance.BorderColor = ThemeEditor.ButtonsBorder;
                    }

                    if (!(control is CheckBox)) control.BackColor = ThemeEditor.ButtonsBackground;
                    control.ForeColor = ThemeEditor.ButtonsForeground;
                }
                else if (control is TextBox || control is RichTextBox)
                {
                    if (control is Classes.BorderedTextBox)
                    {
                        Classes.BorderedTextBox b = control as Classes.BorderedTextBox;
                        b.BorderColor = ThemeEditor.TextBoxesBorder;
                    }

                    if (control is Classes.BorderedRichTextBox)
                    {
                        Classes.BorderedRichTextBox b = control as Classes.BorderedRichTextBox;
                        b.BorderColor = ThemeEditor.TextBoxesBorder;
                    }

                    control.BackColor = ThemeEditor.TextBoxesBackground;
                    control.ForeColor = ThemeEditor.TextBoxesForeground;
                }
                else if (control is Label)
                {
                    control.BackColor = ThemeEditor.LabelTransparent ? Color.Transparent : ThemeEditor.LabelBackground;
                    control.ForeColor = ThemeEditor.LabelForeground;
                }
                else if (control is ListBox)
                {
                    control.BackColor = ThemeEditor.ButtonsBackground;
                    control.ForeColor = ThemeEditor.ButtonsForeground;
                }
                else if (control is TabPage)
                {
                    ApplyTheme(control.Controls);

                    control.BackColor = ThemeEditor.ButtonsBackground;
                    control.ForeColor = ThemeEditor.ButtonsForeground;
                }
                else if (control is FlowLayoutPanel || control is Panel || control is TabControl)
                    ApplyTheme(control.Controls);
            }
        }

        #endregion
    }
}