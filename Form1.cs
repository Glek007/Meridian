using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Meridian
{
    public enum PlayerColor { White, Black }
    public enum PieceType { Guard, Messenger, Legate }
    public enum SetupTemplate { Standard, Wedge }

    public class Piece
    {
        public PieceType Type { get; set; }
        public PlayerColor Owner { get; set; }
        public bool HasAnchor { get; set; }
        public Piece(PieceType type, PlayerColor owner) { Type = type; Owner = owner; }
    }

    public class HexCell
    {
        public int Q { get; }
        public int R { get; }
        public int S => -Q - R;
        public bool IsTradeNode { get; set; }
        public bool IsGrandBazaar { get; set; }
        public Piece Occupant { get; set; }
        public PointF CenterPixel { get; set; }

        public HexCell(int q, int r) { Q = q; R = r; }
    }

    public partial class Form1 : Form
    {
        private List<HexCell> board = new List<HexCell>();
        private const int BoardRadius = 4; // 61 ячейка
        private float hexSize = 28f;

        // Состояние игры
        private PlayerColor currentPlayer = PlayerColor.White;
        private SetupTemplate currentTemplate = SetupTemplate.Standard;
        private bool vsBot = true;
        private bool botThinking = false;
        private int actionPoints = 0;
        private bool diceRolled = false;
        private bool gameOver = false;
        private bool frontierBonusClaimedThisTurn = false;
        private int whiteCoins = 3, blackCoins = 3;
        private List<Piece> whiteReserve = new List<Piece>();
        private List<Piece> blackReserve = new List<Piece>();

        // Выделение, ходы и режим "Свиты"
        private HexCell selectedCell = null;
        private HexCell hoveredCell = null;
        private Piece selectedReservePiece = null;
        private bool freeDropMode = false;
        private bool selectingRetinuePiece = false;
        private HexCell retinueDestination = null;
        private Dictionary<HexCell, int> validMoves = new Dictionary<HexCell, int>();

        // Анимация крупного броска кубика по центру экрана
        private int lastRolledValue = 0;
        private int dicePopupAlpha = 0;
        private System.Windows.Forms.Timer dicePopupTimer;

        // Визуализация цепей
        private List<(HexCell, HexCell)> winningChainEdges = new List<(HexCell, HexCell)>();
        private HashSet<HexCell> winningNodes = new HashSet<HexCell>();
        private List<(HexCell, HexCell)> threatChainEdges = new List<(HexCell, HexCell)>();
        private HashSet<HexCell> enemyMaxChainNodes = new HashSet<HexCell>();
        private System.Windows.Forms.Timer blinkTimer;
        private bool blinkState = true;

        // Верхняя и нижняя центральные панели управления
        private Panel topBar, bottomBar;
        private FlowLayoutPanel topFlow, bottomFlow1, bottomFlow2;
        private Label lblStatus, lblAP, lblCoins, lblHoverInfo, lblReserveTag;
        private Button btnRoll, btnEndTurn, btnBuyAP, btnDropNormal, btnFreeDrop, btnRestart, btnRules;
        private CheckBox chkRetinue;
        private ComboBox cmbTemplate, cmbMode, cmbReserve;
        private Random rng = new Random();

        private static readonly int[][] HexDirs = {
            new[] { 1, 0 }, new[] { 1, -1 }, new[] { 0, -1 },
            new[] { -1, 0 }, new[] { -1, 1 }, new[] { 0, 1 }
        };

        public Form1()
        {
            this.Text = "МЕРИДИАН — Тактическая гекс-стратегия";
            this.Size = new Size(1080, 820);
            this.MinimumSize = new Size(920, 720);
            this.DoubleBuffered = true;
            this.BackColor = Color.FromArgb(26, 28, 36);

            blinkTimer = new System.Windows.Forms.Timer { Interval = 450 };
            blinkTimer.Tick += (s, e) => { blinkState = !blinkState; Invalidate(); };

            dicePopupTimer = new System.Windows.Forms.Timer { Interval = 35 };
            dicePopupTimer.Tick += (s, e) =>
            {
                dicePopupAlpha -= 10;
                if (dicePopupAlpha <= 0)
                {
                    dicePopupAlpha = 0;
                    dicePopupTimer.Stop();
                }
                Invalidate();
            };

            InitUI();
            InitBoard();
            StartTurn();
        }

        private void TriggerDicePopup(int value)
        {
            lastRolledValue = value;
            dicePopupAlpha = 255;
            dicePopupTimer.Start();
            Invalidate();
        }

        private void InitUI()
        {
            // 1. ВЕРХНЯЯ ПАНЕЛЬ (Статус, ОД, Монеты, Режим и Правила по центру)
            topBar = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.FromArgb(36, 40, 50) };
            topFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 10, 0, 0)
            };

            lblStatus = new Label { AutoSize = true, ForeColor = Color.White, Font = new Font("Segoe UI", 11.5f, FontStyle.Bold), Margin = new Padding(8, 4, 16, 0) };
            lblAP = new Label { AutoSize = true, ForeColor = Color.LightGreen, Font = new Font("Segoe UI", 11f, FontStyle.Bold), Margin = new Padding(8, 5, 16, 0) };
            lblCoins = new Label { AutoSize = true, ForeColor = Color.Gold, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Margin = new Padding(8, 5, 20, 0) };

            cmbMode = new ComboBox { Width = 195, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Color.FromArgb(50, 55, 68), ForeColor = Color.White, Font = new Font("Segoe UI", 9f), Margin = new Padding(6, 4, 6, 0) };
            cmbMode.Items.AddRange(new object[] { "Против Бота (Чёрные)", "Два игрока за одним ПК" });
            cmbMode.SelectedIndex = 0;
            cmbMode.SelectedIndexChanged += (s, e) => { vsBot = (cmbMode.SelectedIndex == 0); };

            cmbTemplate = new ComboBox { Width = 165, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Color.FromArgb(50, 55, 68), ForeColor = Color.White, Font = new Font("Segoe UI", 9f), Margin = new Padding(4, 4, 6, 0) };
            cmbTemplate.Items.AddRange(new object[] { "Линия + Фланги", "Клин в центр" });
            cmbTemplate.SelectedIndex = 0;

            btnRestart = new Button { Width = 85, Height = 28, Text = "Рестарт", BackColor = Color.FromArgb(60, 66, 82), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(4, 2, 6, 0) };
            btnRestart.Click += (s, e) =>
            {
                if (botThinking) return;
                currentTemplate = cmbTemplate.SelectedIndex == 0 ? SetupTemplate.Standard : SetupTemplate.Wedge;
                InitBoard();
                StartTurn();
            };

            btnRules = new Button { Width = 105, Height = 28, Text = "📖 Правила", BackColor = Color.FromArgb(52, 85, 96), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(4, 2, 6, 0) };
            btnRules.Click += (s, e) => ShowRulesDialog();

            topFlow.Controls.AddRange(new Control[] { lblStatus, lblAP, lblCoins, cmbMode, cmbTemplate, btnRestart, btnRules });
            topBar.Controls.Add(topFlow);

            // 2. НИЖНЯЯ ПАНЕЛЬ ДЕЙСТВИЙ (Главные игровые кнопки прямо под доской по центру)
            bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 96, BackColor = Color.FromArgb(36, 40, 50) };

            bottomFlow1 = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight
            };

            btnRoll = new Button { Width = 195, Height = 38, Text = "🎲 Бросить кубик (d4)", BackColor = Color.SteelBlue, ForeColor = Color.White, Font = new Font("Segoe UI", 10f, FontStyle.Bold), FlatStyle = FlatStyle.Flat, Margin = new Padding(6, 4, 6, 4) };
            btnRoll.Click += (s, e) => RollDice();

            btnBuyAP = new Button { Width = 165, Height = 38, Text = "+1 ОД (2 монеты)", BackColor = Color.FromArgb(60, 66, 80), ForeColor = Color.Gold, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), FlatStyle = FlatStyle.Flat, Margin = new Padding(6, 4, 6, 4) };
            btnBuyAP.Click += (s, e) => BuyAP();

            chkRetinue = new CheckBox
            {
                AutoSize = true,
                Text = "Свита Легата (+1 ОД)",
                ForeColor = Color.Khaki,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Margin = new Padding(10, 12, 10, 4)
            };
            chkRetinue.CheckedChanged += (s, e) => { if (selectedCell != null) CalculateValidMoves(selectedCell); Invalidate(); };

            btnEndTurn = new Button { Width = 215, Height = 38, Text = "Завершить ход (Торговля)", BackColor = Color.IndianRed, ForeColor = Color.White, Font = new Font("Segoe UI", 10f, FontStyle.Bold), FlatStyle = FlatStyle.Flat, Margin = new Padding(6, 4, 6, 4) };
            btnEndTurn.Click += (s, e) => SwitchTurn();

            bottomFlow1.Controls.AddRange(new Control[] { btnRoll, btnBuyAP, chkRetinue, btnEndTurn });

            bottomFlow2 = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight
            };

            lblReserveTag = new Label { AutoSize = true, Text = "Ваш Резерв (0):", ForeColor = Color.LightGray, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Margin = new Padding(6, 8, 6, 0) };
            cmbReserve = new ComboBox { Width = 210, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Color.FromArgb(26, 28, 36), ForeColor = Color.White, Font = new Font("Segoe UI", 9.5f), Margin = new Padding(4, 4, 6, 0) };

            btnDropNormal = new Button { Width = 175, Height = 30, Text = "Высадить на край (1 ОД)", BackColor = Color.FromArgb(55, 88, 72), ForeColor = Color.White, Font = new Font("Segoe UI", 9f), FlatStyle = FlatStyle.Flat, Margin = new Padding(4, 3, 6, 0) };
            btnDropNormal.Click += (s, e) => SelectReservePiece(false);

            btnFreeDrop = new Button { Width = 210, Height = 30, Text = "Десант в любую точку (3 мон.)", BackColor = Color.FromArgb(65, 65, 82), ForeColor = Color.Gold, Font = new Font("Segoe UI", 9f), FlatStyle = FlatStyle.Flat, Margin = new Padding(4, 3, 6, 0) };
            btnFreeDrop.Click += (s, e) => SelectReservePiece(true);

            bottomFlow2.Controls.AddRange(new Control[] { lblReserveTag, cmbReserve, btnDropNormal, btnFreeDrop });

            bottomBar.Controls.Add(bottomFlow1);
            bottomBar.Controls.Add(bottomFlow2);

            // 3. СТРОКА ПОДСКАЗОК В САМОМ НИЗУ
            lblHoverInfo = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 28,
                BackColor = Color.FromArgb(20, 22, 28),
                ForeColor = Color.LightGoldenrodYellow,
                Font = new Font("Segoe UI", 9.5f),
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "Наведите курсор на любую клетку поля для подсказки..."
            };

            this.Controls.Add(topBar);
            this.Controls.Add(bottomBar);
            this.Controls.Add(lblHoverInfo);
        }

        private void CenterControlBars()
        {
            if (topFlow != null && topBar != null)
                topFlow.Left = Math.Max(10, (topBar.ClientSize.Width - topFlow.Width) / 2);

            if (bottomFlow1 != null && bottomBar != null)
            {
                bottomFlow1.Top = 6;
                bottomFlow1.Left = Math.Max(10, (bottomBar.ClientSize.Width - bottomFlow1.Width) / 2);
            }

            if (bottomFlow2 != null && bottomBar != null)
            {
                bottomFlow2.Top = 54;
                bottomFlow2.Left = Math.Max(10, (bottomBar.ClientSize.Width - bottomFlow2.Width) / 2);
            }
        }

        private void ShowRulesDialog()
        {
            string rulesText =
                "ЦЕЛЬ ИГРЫ «МЕРИДИАН»:\n" +
                "• Построить непрерывную цепь из своих фишек между противоположными краями поля:\n" +
                "  — БЕЛЫЕ соединяют Северо-Запад (верх-лево) и Юго-Восток (низ-право).\n" +
                "  — ЧЁРНЫЕ соединяют Запад (лево) и Восток (право).\n\n" +
                "ХОД ИГРОКА (3 ФАЗЫ):\n" +
                "1. Бросок кубика d4 — даёт от 1 до 4 Очков Действий (ОД).\n" +
                "2. Действия: движение фишек, захват врагов (захваченная фишка перекрашивается и попадает в ваш Резерв), высадка из Резерва (1 ОД), покупка +1 ОД (2 монеты) или десант в любую точку (3 монеты).\n" +
                "3. Завершение хода (Торговля): +2 монеты за Главный базар в центре и +1 монета за каждый золотой Торговый узел под вашим контролем.\n\n" +
                "ФИШКИ И ОСОБЫЕ ЗОНЫ:\n" +
                "• Стражник (С): ходит на 1 соседний гекс (1 ОД).\n" +
                "• Гонец (Г): ходит на 1 гекс (1 ОД) или перепрыгивает через 1 гекс по прямой (2 ОД).\n" +
                "• Легат (Л): ходит на 1 или 2 гекса по прямой оси; образует «Мост Легата» через 1 пустой гекс; захватывает врагов на узлах без налога (+1 монета из банка); высаживается из Резерва на любой свободный узел; может утянуть соседнего союзника («Свита» за +1 ОД).\n" +
                "• Фронтиры (бирюзовые края СВ и ЮЗ): сюда можно сбрасывать резерв, здесь фишки нельзя захватить, а первый вход на фронтир за ход даёт +1 монету (но победную цепь через фронтир вести нельзя).\n" +
                "• Якорь (⚓): фишка, дошедшая до противоположного края врага, получает неуязвимость.";

            MessageBox.Show(rulesText, "Правила игры «Меридиан»", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void InitBoard()
        {
            blinkTimer.Stop();
            dicePopupTimer.Stop();
            dicePopupAlpha = 0;
            board.Clear();
            whiteReserve.Clear();
            blackReserve.Clear();
            winningChainEdges.Clear();
            winningNodes.Clear();
            threatChainEdges.Clear();
            enemyMaxChainNodes.Clear();
            whiteCoins = 3;
            blackCoins = 3;
            currentPlayer = PlayerColor.White;
            gameOver = false;
            botThinking = false;

            for (int q = -BoardRadius; q <= BoardRadius; q++)
            {
                int r1 = Math.Max(-BoardRadius, -q - BoardRadius);
                int r2 = Math.Min(BoardRadius, -q + BoardRadius);
                for (int r = r1; r <= r2; r++)
                {
                    board.Add(new HexCell(q, r));
                }
            }

            var center = GetCell(0, 0);
            if (center != null) { center.IsTradeNode = true; center.IsGrandBazaar = true; }
            SetTradeNode(2, -2);
            SetTradeNode(-2, 2);
            SetTradeNode(1, 2);
            SetTradeNode(-1, -2);

            ApplySetupTemplate();
            UpdateBoardLayout();
            RecalculateChainsVisuals();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateBoardLayout();
            CenterControlBars();
            Invalidate();
        }

        private void UpdateBoardLayout()
        {
            if (board == null || board.Count == 0) return;

            float topOffset = topBar != null ? topBar.Height : 54f;
            float bottomOffset = (bottomBar != null ? bottomBar.Height : 96f) + (lblHoverInfo != null ? lblHoverInfo.Height : 28f);

            float availWidth = Math.Max(300f, this.ClientSize.Width);
            float availHeight = Math.Max(280f, this.ClientSize.Height - topOffset - bottomOffset);

            float centerX = availWidth / 2f;
            float centerY = topOffset + availHeight / 2f;

            float minSide = Math.Min(availWidth * 0.85f, availHeight);
            hexSize = Math.Max(20f, minSide / 18.2f);

            foreach (var cell in board)
            {
                float x = hexSize * (3f / 2f * cell.Q);
                float y = hexSize * ((float)Math.Sqrt(3) / 2f * cell.Q + (float)Math.Sqrt(3) * cell.R);
                cell.CenterPixel = new PointF(centerX + x, centerY + y);
            }
        }

        private void ApplySetupTemplate()
        {
            if (currentTemplate == SetupTemplate.Standard)
            {
                PlaceInitialPiece(0, -4, PieceType.Guard, PlayerColor.White);
                PlaceInitialPiece(1, -4, PieceType.Messenger, PlayerColor.White);
                PlaceInitialPiece(2, -4, PieceType.Guard, PlayerColor.White);
                PlaceInitialPiece(3, -4, PieceType.Messenger, PlayerColor.White);
                PlaceInitialPiece(4, -4, PieceType.Guard, PlayerColor.White);
                PlaceInitialPiece(2, -3, PieceType.Legate, PlayerColor.White);

                PlaceInitialPiece(-4, 0, PieceType.Guard, PlayerColor.Black);
                PlaceInitialPiece(-4, 1, PieceType.Messenger, PlayerColor.Black);
                PlaceInitialPiece(-4, 2, PieceType.Guard, PlayerColor.Black);
                PlaceInitialPiece(-4, 3, PieceType.Messenger, PlayerColor.Black);
                PlaceInitialPiece(-4, 4, PieceType.Guard, PlayerColor.Black);
                PlaceInitialPiece(-3, 2, PieceType.Legate, PlayerColor.Black);
            }
            else
            {
                PlaceInitialPiece(1, -4, PieceType.Guard, PlayerColor.White);
                PlaceInitialPiece(2, -4, PieceType.Guard, PlayerColor.White);
                PlaceInitialPiece(3, -4, PieceType.Guard, PlayerColor.White);
                PlaceInitialPiece(1, -3, PieceType.Messenger, PlayerColor.White);
                PlaceInitialPiece(3, -3, PieceType.Messenger, PlayerColor.White);
                PlaceInitialPiece(2, -3, PieceType.Legate, PlayerColor.White);

                PlaceInitialPiece(-4, 1, PieceType.Guard, PlayerColor.Black);
                PlaceInitialPiece(-4, 2, PieceType.Guard, PlayerColor.Black);
                PlaceInitialPiece(-4, 3, PieceType.Guard, PlayerColor.Black);
                PlaceInitialPiece(-3, 1, PieceType.Messenger, PlayerColor.Black);
                PlaceInitialPiece(-3, 3, PieceType.Messenger, PlayerColor.Black);
                PlaceInitialPiece(-3, 2, PieceType.Legate, PlayerColor.Black);
            }
        }

        private void SetTradeNode(int q, int r) { var c = GetCell(q, r); if (c != null) c.IsTradeNode = true; }
        private void PlaceInitialPiece(int q, int r, PieceType type, PlayerColor owner) { var c = GetCell(q, r); if (c != null) c.Occupant = new Piece(type, owner); }
        private HexCell GetCell(int q, int r) => board.FirstOrDefault(c => c.Q == q && c.R == r);

        private List<HexCell> GetNeighbors(HexCell cell)
        {
            var list = new List<HexCell>();
            foreach (var d in HexDirs)
            {
                var n = GetCell(cell.Q + d[0], cell.R + d[1]);
                if (n != null) list.Add(n);
            }
            return list;
        }

        private bool IsWhiteEdge(HexCell c) => c.R == -BoardRadius || c.R == BoardRadius;
        private bool IsBlackEdge(HexCell c) => c.Q == -BoardRadius || c.Q == BoardRadius;
        private bool IsPureFrontier(HexCell c) => Math.Abs(c.Q + c.R) == BoardRadius && !IsWhiteEdge(c) && !IsBlackEdge(c);

        private bool IsStartEdge(HexCell c, PlayerColor p) =>
            (p == PlayerColor.White && c.R == -BoardRadius) || (p == PlayerColor.Black && c.Q == -BoardRadius);

        private bool IsTargetEdge(HexCell c, PlayerColor p) =>
            (p == PlayerColor.White && c.R == BoardRadius) || (p == PlayerColor.Black && c.Q == BoardRadius);

        private void StartTurn()
        {
            diceRolled = false;
            actionPoints = 0;
            frontierBonusClaimedThisTurn = false;
            selectingRetinuePiece = false;
            retinueDestination = null;
            chkRetinue.Checked = false;
            ClearSelection();
            RecalculateChainsVisuals();
            UpdateUI();
            CenterControlBars();

            if (vsBot && currentPlayer == PlayerColor.Black && !gameOver)
            {
                _ = RunBotTurnAsync();
            }
        }

        private void RollDice()
        {
            if (diceRolled || gameOver || botThinking) return;
            actionPoints = rng.Next(1, 5);
            diceRolled = true;
            TriggerDicePopup(actionPoints);
            UpdateUI();
        }

        private void BuyAP()
        {
            if (!diceRolled || gameOver || botThinking) return;
            if (currentPlayer == PlayerColor.White && whiteCoins >= 2) { whiteCoins -= 2; actionPoints++; }
            else if (currentPlayer == PlayerColor.Black && blackCoins >= 2) { blackCoins -= 2; actionPoints++; }
            UpdateUI();
        }

        private void SwitchTurn()
        {
            if (gameOver || selectingRetinuePiece || botThinking) return;
            EndTurnInternal();
        }

        private void EndTurnInternal()
        {
            int income = 0;
            foreach (var c in board.Where(c => c.IsTradeNode && c.Occupant != null && c.Occupant.Owner == currentPlayer))
                income += c.IsGrandBazaar ? 2 : 1;

            if (currentPlayer == PlayerColor.White) whiteCoins += income;
            else blackCoins += income;

            currentPlayer = (currentPlayer == PlayerColor.White) ? PlayerColor.Black : PlayerColor.White;
            StartTurn();
        }

        private async Task RunBotTurnAsync()
        {
            botThinking = true;
            UpdateUI();
            await Task.Delay(500);

            actionPoints = rng.Next(1, 5);
            diceRolled = true;
            TriggerDicePopup(actionPoints);
            UpdateUI();
            await Task.Delay(750);

            if (blackCoins >= 4 && actionPoints <= 2)
            {
                blackCoins -= 2;
                actionPoints++;
                UpdateUI();
                await Task.Delay(400);
            }

            int safetyCounter = 0;
            while (actionPoints > 0 && !gameOver && safetyCounter < 10)
            {
                safetyCounter++;
                bool didAction = ExecuteBestBotMove();
                if (!didAction) break;

                RecalculateChainsVisuals();
                UpdateUI();

                if (TryFindWinningPath(PlayerColor.Black, out var wEdges, out var wNodes))
                {
                    winningChainEdges = wEdges;
                    winningNodes = wNodes;
                    gameOver = true;
                    botThinking = false;
                    blinkTimer.Start();
                    Invalidate();
                    MessageBox.Show("Победа ЧЁРНЫХ (Бот)! Запад и Восток соединены!", "Партия завершена");
                    return;
                }

                await Task.Delay(550);
            }

            botThinking = false;
            if (!gameOver) EndTurnInternal();
        }

        private bool ExecuteBestBotMove()
        {
            int bestScore = int.MinValue;
            Action bestAction = null;

            var blackCluster = GetConnectedHomeCluster(PlayerColor.Black);

            var myCells = board.Where(c => c.Occupant != null && c.Occupant.Owner == PlayerColor.Black).ToList();
            foreach (var origin in myCells)
            {
                var moves = GetMovesForCell(origin, PlayerColor.Black);
                foreach (var kv in moves)
                {
                    HexCell target = kv.Key;
                    int score = 0;

                    score += (target.Q - origin.Q) * 18;

                    if (target.Occupant != null && target.Occupant.Owner == PlayerColor.White)
                    {
                        score += 55;
                        if (target.Occupant.Type == PieceType.Legate) score += 25;
                    }

                    if (target.IsGrandBazaar) score += 35;
                    else if (target.IsTradeNode) score += 22;

                    if (IsTargetEdge(target, PlayerColor.Black)) score += 45;
                    if (GetNeighbors(target).Any(n => blackCluster.Contains(n))) score += 15;

                    var savedOcc = target.Occupant;
                    var moving = origin.Occupant;
                    origin.Occupant = null;
                    target.Occupant = moving;
                    if (TryFindWinningPath(PlayerColor.Black, out _, out _)) score += 10000;
                    target.Occupant = savedOcc;
                    origin.Occupant = moving;

                    score += rng.Next(0, 8);

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestAction = () =>
                        {
                            selectedCell = origin;
                            validMoves = moves;
                            ExecuteMove(target, silentWinCheck: true);
                        };
                    }
                }
            }

            if (blackReserve.Count > 0 && actionPoints >= 1)
            {
                Piece pieceToDrop = blackReserve.OrderByDescending(p => p.Type == PieceType.Legate ? 3 : (p.Type == PieceType.Messenger ? 2 : 1)).First();
                foreach (var cell in board.Where(c => c.Occupant == null))
                {
                    bool isHomeEdge = IsStartEdge(cell, PlayerColor.Black);
                    bool touchesHomeChain = GetNeighbors(cell).Any(n => blackCluster.Contains(n));
                    bool isFrontier = IsPureFrontier(cell);
                    bool isLegateTradeDrop = pieceToDrop.Type == PieceType.Legate && cell.IsTradeNode;

                    if (isHomeEdge || touchesHomeChain || isFrontier || isLegateTradeDrop)
                    {
                        int score = 30 + (cell.Q + 4) * 14;
                        if (cell.IsGrandBazaar) score += 35;
                        else if (cell.IsTradeNode) score += 20;

                        cell.Occupant = pieceToDrop;
                        if (TryFindWinningPath(PlayerColor.Black, out _, out _)) score += 10000;
                        cell.Occupant = null;

                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestAction = () =>
                            {
                                selectedReservePiece = pieceToDrop;
                                freeDropMode = false;
                                validMoves[cell] = 1;
                                ExecuteMove(cell, silentWinCheck: true);
                            };
                        }
                    }
                }
            }

            if (bestAction != null && bestScore > -10)
            {
                bestAction();
                return true;
            }
            return false;
        }

        private void SelectReservePiece(bool isFreeDrop)
        {
            if (!diceRolled || gameOver || selectingRetinuePiece || botThinking) return;
            var res = currentPlayer == PlayerColor.White ? whiteReserve : blackReserve;
            if (res.Count == 0)
            {
                MessageBox.Show("Ваш Резерв пока пуст! Захватите фишку соперника на поле.");
                return;
            }
            if (cmbReserve.SelectedIndex < 0 || cmbReserve.SelectedIndex >= res.Count) return;

            if (isFreeDrop)
            {
                int coins = currentPlayer == PlayerColor.White ? whiteCoins : blackCoins;
                if (coins < 3) { MessageBox.Show("Нужно 3 монеты для десанта в любую точку!"); return; }
            }
            else if (actionPoints < 1)
            {
                MessageBox.Show("Нужно минимум 1 ОД для сброса из резерва!");
                return;
            }

            selectedCell = null;
            selectedReservePiece = res[cmbReserve.SelectedIndex];
            freeDropMode = isFreeDrop;
            validMoves.Clear();

            HashSet<HexCell> connectedToHome = GetConnectedHomeCluster(currentPlayer);

            foreach (var cell in board)
            {
                if (cell.Occupant != null) continue;
                if (isFreeDrop)
                {
                    validMoves[cell] = 0;
                }
                else
                {
                    bool isHomeEdge = IsStartEdge(cell, currentPlayer);
                    bool touchesHomeChain = GetNeighbors(cell).Any(n => connectedToHome.Contains(n));
                    bool isFrontier = IsPureFrontier(cell);
                    bool isLegateTradeDrop = selectedReservePiece.Type == PieceType.Legate && cell.IsTradeNode;

                    if (isHomeEdge || touchesHomeChain || isFrontier || isLegateTradeDrop)
                        validMoves[cell] = 1;
                }
            }
            Invalidate();
        }

        private List<HexCell> GetChainNeighbors(HexCell cell, PlayerColor player)
        {
            var result = new List<HexCell>();
            if (IsPureFrontier(cell)) return result;

            foreach (var n in GetNeighbors(cell))
            {
                if (!IsPureFrontier(n) && n.Occupant != null && n.Occupant.Owner == player)
                    result.Add(n);
            }

            foreach (var d in HexDirs)
            {
                HexCell mid = GetCell(cell.Q + d[0], cell.R + d[1]);
                HexCell far = GetCell(cell.Q + d[0] * 2, cell.R + d[1] * 2);
                if (mid != null && far != null && mid.Occupant == null && !IsPureFrontier(far))
                {
                    if (far.Occupant != null && far.Occupant.Owner == player)
                    {
                        bool hasLegate = (cell.Occupant?.Type == PieceType.Legate) || (far.Occupant?.Type == PieceType.Legate);
                        if (hasLegate) result.Add(far);
                    }
                }
            }
            return result;
        }

        private HashSet<HexCell> GetConnectedHomeCluster(PlayerColor player)
        {
            var visited = new HashSet<HexCell>();
            var queue = new Queue<HexCell>();

            foreach (var c in board.Where(c => IsStartEdge(c, player) && c.Occupant != null && c.Occupant.Owner == player))
            {
                visited.Add(c);
                queue.Enqueue(c);
            }

            while (queue.Count > 0)
            {
                var curr = queue.Dequeue();
                foreach (var n in GetChainNeighbors(curr, player))
                {
                    if (!visited.Contains(n))
                    {
                        visited.Add(n);
                        queue.Enqueue(n);
                    }
                }
            }
            return visited;
        }

        private bool TryFindWinningPath(PlayerColor player, out List<(HexCell, HexCell)> edges, out HashSet<HexCell> nodes)
        {
            edges = new List<(HexCell, HexCell)>();
            nodes = new HashSet<HexCell>();

            var parent = new Dictionary<HexCell, HexCell>();
            var queue = new Queue<HexCell>();

            foreach (var c in board.Where(c => IsStartEdge(c, player) && c.Occupant != null && c.Occupant.Owner == player))
            {
                parent[c] = null;
                queue.Enqueue(c);
            }

            HexCell targetReached = null;
            while (queue.Count > 0)
            {
                var curr = queue.Dequeue();
                if (IsTargetEdge(curr, player))
                {
                    targetReached = curr;
                    break;
                }

                foreach (var n in GetChainNeighbors(curr, player))
                {
                    if (!parent.ContainsKey(n))
                    {
                        parent[n] = curr;
                        queue.Enqueue(n);
                    }
                }
            }

            if (targetReached == null) return false;

            var currNode = targetReached;
            while (currNode != null)
            {
                nodes.Add(currNode);
                var prev = parent[currNode];
                if (prev != null) edges.Add((prev, currNode));
                currNode = prev;
            }
            return true;
        }

        private void RecalculateChainsVisuals()
        {
            threatChainEdges.Clear();
            enemyMaxChainNodes.Clear();

            PlayerColor enemy = currentPlayer == PlayerColor.White ? PlayerColor.Black : PlayerColor.White;
            enemyMaxChainNodes = GetConnectedHomeCluster(enemy);

            var myCluster = GetConnectedHomeCluster(currentPlayer);
            if (myCluster.Count == 0) return;

            bool nearWin = false;
            foreach (var c in myCluster)
            {
                foreach (var n in GetNeighbors(c))
                {
                    if (!IsPureFrontier(n) && n.Occupant == null)
                    {
                        if (IsTargetEdge(n, currentPlayer) || GetNeighbors(n).Any(nn => !IsPureFrontier(nn) && nn.Occupant != null && nn.Occupant.Owner == currentPlayer && IsTargetEdge(nn, currentPlayer)))
                        {
                            nearWin = true;
                            break;
                        }
                    }
                }
            }

            if (nearWin)
            {
                foreach (var c in myCluster)
                    foreach (var n in GetChainNeighbors(c, currentPlayer))
                        if (myCluster.Contains(n))
                            threatChainEdges.Add((c, n));
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            HexCell underMouse = board.FirstOrDefault(c => Distance(c.CenterPixel, e.Location) < hexSize * 0.85f);
            if (underMouse != hoveredCell)
            {
                hoveredCell = underMouse;
                UpdateHoverHint();
                Invalidate();
            }
        }

        private void UpdateHoverHint()
        {
            if (hoveredCell == null)
            {
                lblHoverInfo.Text = "Наведите курсор на любую клетку поля для подсказки...";
                return;
            }

            string zone = "Обычный гекс";
            if (hoveredCell.IsGrandBazaar) zone = "Главный базар (+2 монеты в конце хода)";
            else if (hoveredCell.IsTradeNode) zone = "Торговый узел (+1 монета в конце хода)";
            else if (IsPureFrontier(hoveredCell)) zone = "Нейтральный фронтир (иммунитет к захвату, +1 монета за 1-й вход)";
            else if (hoveredCell.R == -BoardRadius) zone = "Край: Северо-Запад (старт Белых)";
            else if (hoveredCell.R == BoardRadius) zone = "Край: Юго-Восток (цель Белых)";
            else if (hoveredCell.Q == -BoardRadius) zone = "Край: Запад (старт Чёрных)";
            else if (hoveredCell.Q == BoardRadius) zone = "Край: Восток (цель Чёрных)";

            string occInfo = "пусто";
            if (hoveredCell.Occupant != null)
            {
                string owner = hoveredCell.Occupant.Owner == PlayerColor.White ? "Белый" : "Чёрный";
                string pName = hoveredCell.Occupant.Type == PieceType.Guard ? "Стражник" : (hoveredCell.Occupant.Type == PieceType.Messenger ? "Гонец" : "Легат");
                occInfo = $"{owner} {pName}" + (hoveredCell.Occupant.HasAnchor ? " [ЯКОРЬ]" : "");
            }

            string moveHint = "";
            if (validMoves.TryGetValue(hoveredCell, out int cost))
            {
                moveHint = freeDropMode ? "  -->  [КЛИК: Десант за 3 монеты]" : $"  -->  [КЛИК: Ход за {cost} ОД]";
            }

            lblHoverInfo.Text = $"{zone} | Фишка: {occInfo}{moveHint}";
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (!diceRolled || gameOver || botThinking) return;

            HexCell clicked = board.FirstOrDefault(c => Distance(c.CenterPixel, e.Location) < hexSize * 0.85f);
            if (clicked == null)
            {
                if (!selectingRetinuePiece) ClearSelection();
                return;
            }

            if (selectingRetinuePiece)
            {
                if (validMoves.ContainsKey(clicked))
                {
                    Piece follower = clicked.Occupant;
                    clicked.Occupant = null;
                    retinueDestination.Occupant = follower;
                    actionPoints -= 1;
                }
                selectingRetinuePiece = false;
                retinueDestination = null;
                chkRetinue.Checked = false;
                FinishActionAndCheckWin();
                return;
            }

            if (validMoves.ContainsKey(clicked))
            {
                ExecuteMove(clicked);
                return;
            }

            if (clicked.Occupant != null && clicked.Occupant.Owner == currentPlayer)
            {
                ClearSelection();
                selectedCell = clicked;
                CalculateValidMoves(clicked);
                Invalidate();
            }
            else
            {
                ClearSelection();
            }
        }

        private void CalculateValidMoves(HexCell origin)
        {
            validMoves = GetMovesForCell(origin, currentPlayer);
        }

        private Dictionary<HexCell, int> GetMovesForCell(HexCell origin, PlayerColor player)
        {
            var moves = new Dictionary<HexCell, int>();
            Piece p = origin.Occupant;
            if (p == null || actionPoints < 1) return moves;

            bool useRetinue = (player == PlayerColor.White) && chkRetinue.Checked;

            foreach (var d in HexDirs)
            {
                HexCell step1 = GetCell(origin.Q + d[0], origin.R + d[1]);
                if (step1 != null && CanEnterCell(step1, 1, p, player))
                {
                    if (p.Type == PieceType.Legate && useRetinue)
                    {
                        if (actionPoints >= 2) moves[step1] = 1;
                    }
                    else
                    {
                        moves[step1] = 1;
                    }
                }

                if (p.Type == PieceType.Messenger && actionPoints >= 2)
                {
                    bool blockedByAnchor = step1 != null && step1.Occupant != null &&
                                           step1.Occupant.Owner != player && step1.Occupant.HasAnchor;
                    if (!blockedByAnchor)
                    {
                        HexCell step2 = GetCell(origin.Q + d[0] * 2, origin.R + d[1] * 2);
                        if (step2 != null && CanEnterCell(step2, 2, p, player))
                            moves[step2] = 2;
                    }
                }

                if (p.Type == PieceType.Legate && actionPoints >= 2 && !useRetinue)
                {
                    if (step1 != null && step1.Occupant == null)
                    {
                        HexCell step2 = GetCell(origin.Q + d[0] * 2, origin.R + d[1] * 2);
                        if (step2 != null && CanEnterCell(step2, 2, p, player))
                            moves[step2] = 2;
                    }
                }
            }
            return moves;
        }

        private bool CanEnterCell(HexCell target, int apCost, Piece movingPiece, PlayerColor player)
        {
            if (actionPoints < apCost) return false;
            if (target.Occupant == null) return true;
            if (target.Occupant.Owner == player) return false;

            if (target.Occupant.HasAnchor) return false;
            if (IsPureFrontier(target)) return false;

            if (target.IsTradeNode && movingPiece.Type != PieceType.Legate)
            {
                int myCoins = player == PlayerColor.White ? whiteCoins : blackCoins;
                if (myCoins < 1) return false;
            }
            return true;
        }

        private void ExecuteMove(HexCell target, bool silentWinCheck = false)
        {
            int cost = validMoves[target];
            Piece activePiece = null;
            HexCell oldOrigin = selectedCell;
            bool enteredFrontier = IsPureFrontier(target);

            if (selectedReservePiece != null)
            {
                var res = currentPlayer == PlayerColor.White ? whiteReserve : blackReserve;
                res.Remove(selectedReservePiece);
                selectedReservePiece.HasAnchor = false;
                target.Occupant = selectedReservePiece;
                activePiece = selectedReservePiece;

                if (freeDropMode)
                {
                    if (currentPlayer == PlayerColor.White) whiteCoins -= 3; else blackCoins -= 3;
                }
                else
                {
                    actionPoints -= cost;
                }
            }
            else if (selectedCell != null)
            {
                activePiece = selectedCell.Occupant;

                if (target.Occupant != null && target.Occupant.Owner != currentPlayer)
                {
                    if (target.IsTradeNode)
                    {
                        if (activePiece.Type == PieceType.Legate)
                        {
                            if (currentPlayer == PlayerColor.White) whiteCoins++; else blackCoins++;
                        }
                        else
                        {
                            if (currentPlayer == PlayerColor.White) { whiteCoins--; blackCoins++; }
                            else { blackCoins--; whiteCoins++; }
                        }
                    }

                    Piece captured = target.Occupant;
                    captured.Owner = currentPlayer;
                    captured.HasAnchor = false;
                    if (currentPlayer == PlayerColor.White) whiteReserve.Add(captured);
                    else blackReserve.Add(captured);
                }

                selectedCell.Occupant = null;
                target.Occupant = activePiece;
                actionPoints -= cost;
            }

            if (enteredFrontier && !frontierBonusClaimedThisTurn)
            {
                frontierBonusClaimedThisTurn = true;
                if (currentPlayer == PlayerColor.White) whiteCoins++; else blackCoins++;
            }

            if (activePiece != null && IsTargetEdge(target, currentPlayer))
                activePiece.HasAnchor = true;

            if (!silentWinCheck && activePiece != null && activePiece.Type == PieceType.Legate && oldOrigin != null && cost == 1 && chkRetinue.Checked && actionPoints >= 1)
            {
                var adjacentAllies = GetNeighbors(oldOrigin).Where(n => n.Occupant != null && n.Occupant.Owner == currentPlayer && n != target).ToList();
                if (adjacentAllies.Count > 0)
                {
                    ClearSelection();
                    selectingRetinuePiece = true;
                    retinueDestination = oldOrigin;
                    foreach (var allyCell in adjacentAllies) validMoves[allyCell] = 1;
                    UpdateUI();
                    return;
                }
            }

            if (silentWinCheck)
            {
                ClearSelection();
            }
            else
            {
                FinishActionAndCheckWin();
            }
        }

        private void FinishActionAndCheckWin()
        {
            ClearSelection();
            RecalculateChainsVisuals();
            UpdateUI();

            if (TryFindWinningPath(currentPlayer, out var wEdges, out var wNodes))
            {
                winningChainEdges = wEdges;
                winningNodes = wNodes;
                gameOver = true;
                blinkTimer.Start();
                Invalidate();

                string winner = currentPlayer == PlayerColor.White ? "БЕЛЫЕ (Северо-Запад — Юго-Восток)" : "ЧЁРНЫЕ (Запад — Восток)";
                MessageBox.Show($"Победа в «Меридиане»! {winner} замкнули непрерывную цепь!", "Партия завершена");
            }
        }

        private void ClearSelection()
        {
            selectedCell = null;
            selectedReservePiece = null;
            freeDropMode = false;
            validMoves.Clear();
            Invalidate();
        }

        private void UpdateUI()
        {
            if (botThinking)
            {
                lblStatus.Text = "Ход: ЧЁРНЫЕ (Бот)";
                lblStatus.ForeColor = Color.Orange;
            }
            else if (selectingRetinuePiece)
            {
                lblStatus.Text = "СВИТА ЛЕГАТА: выберите союзника";
                lblStatus.ForeColor = Color.Khaki;
            }
            else
            {
                lblStatus.Text = currentPlayer == PlayerColor.White ? "Ход: БЕЛЫЕ (СЗ ↔ ЮВ)" : "Ход: ЧЁРНЫЕ (З ↔ В)";
                lblStatus.ForeColor = currentPlayer == PlayerColor.White ? Color.White : Color.LightSlateGray;
            }

            lblAP.Text = diceRolled ? $"ОД: {actionPoints}" : "ОД: бросьте кубик!";
            lblCoins.Text = $"Монеты — Белые: {whiteCoins} | Чёрные: {blackCoins}";

            var res = currentPlayer == PlayerColor.White ? whiteReserve : blackReserve;
            lblReserveTag.Text = $"Ваш Резерв ({res.Count}):";
            cmbReserve.Items.Clear();
            foreach (var p in res)
            {
                string name = p.Type == PieceType.Guard ? "Стражник" : (p.Type == PieceType.Messenger ? "Гонец" : "Легат (сброс на любой узел)");
                cmbReserve.Items.Add(name);
            }
            if (cmbReserve.Items.Count > 0) cmbReserve.SelectedIndex = 0;

            bool humanCanAct = !gameOver && !botThinking;
            btnRoll.Enabled = humanCanAct && !diceRolled;
            btnBuyAP.Enabled = humanCanAct && diceRolled && !selectingRetinuePiece && ((currentPlayer == PlayerColor.White && whiteCoins >= 2) || (currentPlayer == PlayerColor.Black && blackCoins >= 2));
            btnEndTurn.Enabled = humanCanAct && !selectingRetinuePiece;
            btnDropNormal.Enabled = humanCanAct && diceRolled && !selectingRetinuePiece && res.Count > 0;
            btnFreeDrop.Enabled = humanCanAct && diceRolled && !selectingRetinuePiece && res.Count > 0;

            CenterControlBars();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float topOffset = topBar != null ? topBar.Height : 54f;
            float bottomOffset = (bottomBar != null ? bottomBar.Height : 96f) + (lblHoverInfo != null ? lblHoverInfo.Height : 28f);

            float cx = this.ClientSize.Width / 2f;
            float cy = topOffset + (this.ClientSize.Height - topOffset - bottomOffset) / 2f;
            float offset = hexSize * 8.1f;

            using (Font dirFont = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            {
                g.DrawString("СЕВЕРО-ЗАПАД (Белые)", dirFont, Brushes.WhiteSmoke, cx - offset * 0.95f, cy - offset * 0.92f);
                g.DrawString("ЮГО-ВОСТОК (Белые)", dirFont, Brushes.WhiteSmoke, cx + offset * 0.25f, cy + offset * 0.85f);
                g.DrawString("ЗАПАД\n(Чёрные)", dirFont, Brushes.LightSlateGray, cx - offset * 1.18f, cy - 15);
                g.DrawString("ВОСТОК\n(Чёрные)", dirFont, Brushes.LightSlateGray, cx + offset * 0.88f, cy - 15);
                g.DrawString("СЕВЕРО-ВОСТОК\n(Фронтир)", dirFont, Brushes.MediumAquamarine, cx + offset * 0.35f, cy - offset * 0.92f);
                g.DrawString("ЮГО-ЗАПАД\n(Фронтир)", dirFont, Brushes.MediumAquamarine, cx - offset * 0.95f, cy + offset * 0.80f);
            }

            foreach (var cell in board)
            {
                PointF[] pts = GetHexPointsFlatTop(cell.CenterPixel, hexSize - 1.5f);

                Color fill = Color.FromArgb(50, 55, 68);
                bool wEdge = IsWhiteEdge(cell);
                bool bEdge = IsBlackEdge(cell);

                if (wEdge) fill = Color.FromArgb(78, 86, 104);
                if (bEdge) fill = Color.FromArgb(34, 37, 46);
                if (wEdge && bEdge) fill = Color.FromArgb(58, 63, 76);
                if (IsPureFrontier(cell)) fill = Color.FromArgb(42, 74, 72);

                if (cell.IsTradeNode) fill = cell.IsGrandBazaar ? Color.FromArgb(165, 125, 30) : Color.FromArgb(115, 90, 32);

                if (cell == selectedCell) fill = Color.MediumSeaGreen;
                else if (validMoves.ContainsKey(cell)) fill = selectingRetinuePiece ? Color.Goldenrod : Color.FromArgb(65, 145, 95);

                using (Brush b = new SolidBrush(fill)) g.FillPolygon(b, pts);

                Color borderColor = cell == hoveredCell ? Color.White : (cell.IsGrandBazaar ? Color.Orange : (cell.IsTradeNode ? Color.Gold : (IsPureFrontier(cell) ? Color.MediumAquamarine : Color.FromArgb(85, 90, 105))));
                float borderWidth = (cell == hoveredCell || cell.IsTradeNode) ? 2.2f : 1f;
                using (Pen p = new Pen(borderColor, borderWidth)) g.DrawPolygon(p, pts);
            }

            if (threatChainEdges.Count > 0 && !gameOver)
            {
                using (Pen threatPen = new Pen(Color.Yellow, 3f) { DashStyle = DashStyle.Dash })
                {
                    foreach (var (a, b) in threatChainEdges)
                        g.DrawLine(threatPen, a.CenterPixel, b.CenterPixel);
                }
            }

            if (winningChainEdges.Count > 0 && blinkState)
            {
                using (Pen winPen = new Pen(Color.Gold, 5.5f))
                {
                    foreach (var (a, b) in winningChainEdges)
                        g.DrawLine(winPen, a.CenterPixel, b.CenterPixel);
                }
            }

            foreach (var cell in board)
            {
                if (cell.Occupant == null) continue;

                float r = hexSize * 0.56f;
                RectangleF rect = new RectangleF(cell.CenterPixel.X - r, cell.CenterPixel.Y - r, r * 2, r * 2);

                bool isWhite = cell.Occupant.Owner == PlayerColor.White;
                Color pFill = isWhite ? Color.WhiteSmoke : Color.FromArgb(20, 22, 26);

                Color pBorder = isWhite ? Color.DimGray : Color.Silver;
                float pWidth = 1.8f;

                if (cell.Occupant.HasAnchor) { pBorder = Color.Gold; pWidth = 3f; }
                if (enemyMaxChainNodes.Contains(cell)) { pBorder = Color.Crimson; pWidth = 3f; }
                if (winningNodes.Contains(cell) && blinkState) { pBorder = Color.Gold; pWidth = 4.5f; }

                Brush textBrush = isWhite ? Brushes.Black : Brushes.White;

                using (Brush pb = new SolidBrush(pFill)) g.FillEllipse(pb, rect);
                using (Pen pp = new Pen(pBorder, pWidth)) g.DrawEllipse(pp, rect);

                string label = cell.Occupant.Type == PieceType.Guard ? "С" : (cell.Occupant.Type == PieceType.Messenger ? "Г" : "Л");
                if (cell.Occupant.HasAnchor) label += "⚓";

                using (Font f = new Font("Segoe UI", Math.Max(9f, hexSize * 0.34f), FontStyle.Bold))
                {
                    SizeF sz = g.MeasureString(label, f);
                    g.DrawString(label, f, textBrush, cell.CenterPixel.X - sz.Width / 2, cell.CenterPixel.Y - sz.Height / 2);
                }
            }

            // Крупное всплывающее жёлтое число броска кубика по центру поля
            if (dicePopupAlpha > 0 && lastRolledValue > 0)
            {
                float bigFontSize = Math.Max(90f, Math.Min(cx, cy) * 0.55f);
                string numText = lastRolledValue.ToString();

                using (Font bigFont = new Font("Segoe UI", bigFontSize, FontStyle.Bold))
                {
                    SizeF sz = g.MeasureString(numText, bigFont);
                    float tx = cx - sz.Width / 2f;
                    float ty = cy - sz.Height / 2f;

                    using (Brush shadowBrush = new SolidBrush(Color.FromArgb(dicePopupAlpha, 10, 12, 16)))
                    {
                        g.DrawString(numText, bigFont, shadowBrush, tx + 5, ty + 5);
                        g.DrawString(numText, bigFont, shadowBrush, tx - 3, ty - 3);
                    }

                    using (Brush goldBrush = new SolidBrush(Color.FromArgb(dicePopupAlpha, 255, 220, 40)))
                    {
                        g.DrawString(numText, bigFont, goldBrush, tx, ty);
                    }
                }
            }
        }

        private PointF[] GetHexPointsFlatTop(PointF center, float size)
        {
            PointF[] pts = new PointF[6];
            for (int i = 0; i < 6; i++)
            {
                double angle = Math.PI / 180.0 * (60 * i);
                pts[i] = new PointF(center.X + size * (float)Math.Cos(angle), center.Y + size * (float)Math.Sin(angle));
            }
            return pts;
        }

        private float Distance(PointF a, PointF b) => (float)Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
    }
}
