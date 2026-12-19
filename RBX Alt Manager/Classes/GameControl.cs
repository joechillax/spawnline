using RestSharp;
using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    public partial class GameControl : UserControl
    {
        public Game Game;
        public FavoriteGame Favorite;
        public event EventHandler<GameArgs> Selected;
        public event EventHandler<EventArgs> Exited;

        public GameControl(Game game)
        {
            InitializeComponent();
            GameImage.InitialImage = null; GameImage.ErrorImage = null; GameImage.BorderStyle = BorderStyle.None; GameImage.BackColor = AccountManager.Pal.Card; // no native placeholder icon while it loads
            GameName.Rescale();
            GameName.AutoSize = false; GameName.AutoEllipsis = true; GameName.Height = GameName.Font.Height * 2 + 4; // two lines at most, so every row of the grid lines up; the full name is in the tooltip

            Game = game;

            if (!string.IsNullOrEmpty(Game.Details?.name)) SetName(Game.Details?.name);

            // hover: the tile lights up like the account cards, so it reads as clickable
            void Hot(object s, EventArgs e) { bool on = ClientRectangle.Contains(PointToClient(Cursor.Position)); BackColor = on ? AccountManager.Pal.CardHover : Parent?.BackColor ?? BackColor; }
            foreach (Control c in new Control[] { this, GameImage, GameName }) { c.MouseEnter += Hot; c.MouseLeave += Hot; c.Cursor = Cursors.Hand; }
            ParentChanged += (s, e) => { if (Parent == null) Dispose(); };

            Task.Run(async () =>
            {
                await Game.WaitForDetails();

                if (Disposing) return;

                this.InvokeIfRequired(() => SetName(Game.Details.name));
                
                GameImage.LoadAsync(Game.ImageUrl);
            });
        }

        static readonly ToolTip Tip = new ToolTip();

        public void Rename(string NewName) => SetName(NewName);

        // "[EVENT!] Game" shows as "Game"; the full name stays in the tooltip
        void SetName(string name) { GameName.Text = AccountManager.CleanGameTitle(name); Tip.SetToolTip(GameName, name); }

        public void SetContext(ContextMenuStrip CMS)
        {
            GameName.ContextMenuStrip = CMS;
            GameImage.ContextMenuStrip = CMS;
        }

        private void MouseClicked(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                Selected?.Invoke(this, new GameArgs(Game));
        }

        private void Exit(Action action)
        {
            Exited?.Invoke(this, EventArgs.Empty);

            action.Invoke();
        }

        private void copyPlaceIdToolStripMenuItem_Click(object sender, EventArgs e) =>
            Exit(() => Clipboard.SetText(Game.Details.placeId.ToString()));

        private void copyNameToolStripMenuItem_Click(object sender, EventArgs e) =>
            Exit(() => Clipboard.SetText(Game.Details.name));

        private void copyPlaceLinkToolStripMenuItem_Click(object sender, EventArgs e) =>
            Exit(() => Clipboard.SetText($"https://www.roblox.com/games/{Game.Details.placeId}/-"));

        private void copyPlaceDetailsToolStripMenuItem_Click(object sender, EventArgs e) => Exit(() =>
        {
            if (AccountManager.LastValidAccount == null)
            {
                MessageBox.Show("Select a valid account then try again", "Spawnline", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            RestRequest DetailsRequest = new RestRequest($"v1/games/multiget-place-details?placeIds={Game.Details.placeId}");
            DetailsRequest.AddCookie(".ROBLOSECURITY", AccountManager.LastValidAccount?.SecurityToken, "/", ".roblox.com");

            Clipboard.SetText(ServerList.GamesClient.Execute(DetailsRequest).Content);
        });
    }
}