namespace InkDungeon.App;

// A barra de ações do que está escolhido, por cima do desenho: o mesmo do botão direito, sem precisar adivinhar.
internal sealed partial class SketchEditor
{
    internal const string TurnText = "Girar";
    internal const string SmallerText = "Menor";
    internal const string BiggerText = "Maior";
    internal const string CopyText = "Duplicar";
    internal const string MoreText = "Mais…";
    internal const string RemoveText = "Excluir";

    private ToolStrip? _choiceBar;
    private string _choiceShown = "";

    /// <summary>A barra do item escolhido; null enquanto nunca houve um.</summary>
    internal ToolStrip? ChoiceBar => _choiceBar;

    // Tudo o que muda a escolha pede para repintar: é a hora de conferir a barra.
    protected override void OnInvalidated(InvalidateEventArgs e)
    {
        base.OnInvalidated(e);
        SyncChoiceBar();
    }

    private void SyncChoiceBar()
    {
        var kind = _tool == SketchTool.Select && Selected is { } item
            ? item.Type == InkDungeon.Core.Tile.Decor ? "peça" : "objeto"
            : Marking && Chosen is not null ? "marca" : "";
        if (kind == _choiceShown) return;
        _choiceShown = kind;
        if (kind.Length == 0)
        {
            if (_choiceBar is not null) _choiceBar.Visible = false;
            return;
        }

        if (_choiceBar is null)
        {
            _choiceBar = new ToolStrip
            {
                Renderer = Theme.Renderer, BackColor = Theme.Chrome, GripStyle = ToolStripGripStyle.Hidden,
                Dock = DockStyle.None, AutoSize = true, Padding = new Padding(6, 4, 6, 4), CanOverflow = false,
                Cursor = Cursors.Default,
            };
            Controls.Add(_choiceBar);
        }
        _choiceBar.Items.Clear();

        void Button(string text, string tip, System.Action run)
        {
            var button = new ToolStripButton(text)
            {
                DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = tip, Padding = new Padding(4, 2, 4, 2),
            };
            button.Click += (_, _) =>
            {
                run();
                Focus(); // o teclado volta para o desenho
            };
            _choiceBar.Items.Add(button);
        }

        if (kind == "peça")
        {
            Button(TurnText, "Girar 15° (também , e .)", () => RotateSelected(RotateStep));
            Button(SmallerText, "Menor ([)", () => ResizeSelected(-SizeStep * 2));
            Button(BiggerText, "Maior (])", () => ResizeSelected(SizeStep * 2));
            Button(CopyText, "Duplicar (Ctrl+D)", DuplicateSelected);
        }
        else if (kind == "marca")
        {
            Button(SmallerText, "Letra ou alcance menor ([)", () => StepMark(-1));
            Button(BiggerText, "Letra ou alcance maior (])", () => StepMark(1));
        }
        Button(MoreText, "Cor, camada e o resto das opções", () =>
        {
            var under = new System.Drawing.Point(_choiceBar!.Left + _choiceBar.Width / 2, _choiceBar.Top);
            if (_choiceShown == "marca") ShowMarkMenu(under);
            else ShowPieceMenu(under);
        });
        _choiceBar.Items.Add(new ToolStripSeparator());
        Button(RemoveText, "Excluir (Delete)", () =>
        {
            if (_choiceShown == "marca") DeleteMark();
            else DeleteSelected();
        });
        _choiceBar.Visible = true;
        PlaceChoiceBar();
    }

    // Embaixo, no meio: não cobre os botões de cima nem anda atrás da peça.
    private void PlaceChoiceBar()
    {
        if (_choiceBar is null) return;
        var size = _choiceBar.PreferredSize;
        _choiceBar.Size = size;
        _choiceBar.Location = new System.Drawing.Point(
            Math.Max(0, (ClientSize.Width - size.Width) / 2),
            Math.Max(0, ClientSize.Height - size.Height - LogicalToDeviceUnits(12)));
    }
}
