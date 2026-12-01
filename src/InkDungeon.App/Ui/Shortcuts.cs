namespace InkDungeon.App;

/// <summary>O que uma tecla faz. Fica separado do formulário para dar para conferir a tabela.</summary>
internal abstract record KeyAction
{
    internal sealed record Run(AppCommand Command) : KeyAction;
    internal sealed record Pick(SketchTool Tool) : KeyAction;
    internal sealed record LastTrap : KeyAction;
    internal sealed record Width(int Squares) : KeyAction;
    internal sealed record Grid : KeyAction;
    internal sealed record Zoom(int Direction) : KeyAction; // +1 aproxima, -1 afasta, 0 ajusta
}

internal static class Shortcuts
{
    /// <summary>Valem sempre, até com o foco numa caixa de texto.</summary>
    private static readonly Dictionary<Keys, KeyAction> Always = new()
    {
        [Keys.Control | Keys.N] = new KeyAction.Run(AppCommand.New),
        [Keys.Control | Keys.O] = new KeyAction.Run(AppCommand.Open),
        [Keys.Control | Keys.S] = new KeyAction.Run(AppCommand.Save),
        [Keys.Control | Keys.Shift | Keys.S] = new KeyAction.Run(AppCommand.SaveAs),
        [Keys.Control | Keys.E] = new KeyAction.Run(AppCommand.ExportPng),
        [Keys.Control | Keys.G] = new KeyAction.Run(AppCommand.Generate),
        [Keys.F1] = new KeyAction.Run(AppCommand.Help),
        [Keys.F4] = new KeyAction.Run(AppCommand.ToggleSidePanel),
        [Keys.F5] = new KeyAction.Run(AppCommand.Refresh),
        [Keys.F6] = new KeyAction.Run(AppCommand.PopOutPreview),
        [Keys.Control | Keys.D1] = new KeyAction.Run(AppCommand.ShowDrawing),
        [Keys.Control | Keys.D2] = new KeyAction.Run(AppCommand.ShowSplit),
        [Keys.Control | Keys.D3] = new KeyAction.Run(AppCommand.ShowPreview),
        [Keys.Control | Keys.D0] = new KeyAction.Zoom(0),
        [Keys.Control | Keys.NumPad0] = new KeyAction.Zoom(0),
        [Keys.Control | Keys.Oemplus] = new KeyAction.Zoom(1),
        [Keys.Control | Keys.Shift | Keys.Oemplus] = new KeyAction.Zoom(1),
        [Keys.Control | Keys.Add] = new KeyAction.Zoom(1),
        [Keys.Control | Keys.OemMinus] = new KeyAction.Zoom(-1),
        [Keys.Control | Keys.Subtract] = new KeyAction.Zoom(-1),
    };

    /// <summary>Só fora de campos de texto, de números e de listas suspensas.</summary>
    private static readonly Dictionary<Keys, KeyAction> OutsideFields = new()
    {
        [Keys.Control | Keys.Z] = new KeyAction.Run(AppCommand.Undo),
        [Keys.Control | Keys.Y] = new KeyAction.Run(AppCommand.Redo),
        [Keys.Control | Keys.Shift | Keys.Z] = new KeyAction.Run(AppCommand.Redo),
        [Keys.Control | Keys.Alt | Keys.Z] = new KeyAction.Run(AppCommand.Undo), // como no Photoshop
        [Keys.V] = new KeyAction.Pick(SketchTool.Select),
        [Keys.X] = new KeyAction.Pick(SketchTool.Text),
        [Keys.L] = new KeyAction.Pick(SketchTool.Light),
        [Keys.R] = new KeyAction.Pick(SketchTool.Room),
        [Keys.C] = new KeyAction.Pick(SketchTool.Corridor),
        [Keys.B] = new KeyAction.Pick(SketchTool.Erase),
        [Keys.W] = new KeyAction.Pick(SketchTool.Wall),
        [Keys.U] = new KeyAction.Pick(SketchTool.Street),
        [Keys.Q] = new KeyAction.Pick(SketchTool.Square),
        [Keys.O] = new KeyAction.Pick(SketchTool.Circle),
        [Keys.P] = new KeyAction.Pick(SketchTool.Door),
        [Keys.T] = new KeyAction.Pick(SketchTool.Treasure),
        [Keys.E] = new KeyAction.Pick(SketchTool.Entrance),
        [Keys.S] = new KeyAction.Pick(SketchTool.Exit),
        [Keys.H] = new KeyAction.Pick(SketchTool.Pan),
        [Keys.A] = new KeyAction.LastTrap(),
        [Keys.G] = new KeyAction.Grid(),
        [Keys.D1] = new KeyAction.Width(1), [Keys.NumPad1] = new KeyAction.Width(1),
        [Keys.D2] = new KeyAction.Width(2), [Keys.NumPad2] = new KeyAction.Width(2),
        [Keys.D3] = new KeyAction.Width(3), [Keys.NumPad3] = new KeyAction.Width(3),
        [Keys.D5] = new KeyAction.Width(5), [Keys.NumPad5] = new KeyAction.Width(5),
    };

    /// <summary>A ajuda (F1): os atalhos por assunto.</summary>
    public static IReadOnlyList<(string Group, string Keys, string What)> Help { get; } =
    [
        ("Arquivo", "Ctrl+N", "Desenho novo (dá para desfazer)"),
        ("Arquivo", "Ctrl+O", "Abrir um desenho"),
        ("Arquivo", "Ctrl+S / Ctrl+Shift+S", "Salvar o desenho / salvar como"),
        ("Arquivo", "Ctrl+E", "Exportar o PNG do mapa"),
        ("Arquivo", "Ctrl+G", "Gerar um mapa novo"),
        ("Desenho", "R  C  B  P  T  E  S", "Sala, Corredor, Borracha, Porta, Baú, Entrada, Saída"),
        ("Desenho", "W", "Parede por dentro da sala (com Shift, reta)"),
        ("Desenho", "U", "Rua sobre o chão de fora (num mapa vazio, cria o chão)"),
        ("Desenho", "Q  O", "Quadrado e círculo perfeitos (com Shift, retângulo e oval)"),
        ("Selecionar", "V", "Escolher um objeto: arrastar move; as alças giram e mudam o tamanho"),
        ("Selecionar", "[  ]  ou  Ctrl+Roda", "Menor ou maior"),
        ("Selecionar", ",  .  ou  Alt+Roda", "Girar (com Shift, de 1 em 1 grau)"),
        ("Selecionar", "Delete, Ctrl+D", "Excluir, duplicar"),
        ("Selecionar", "Botão direito", "Trocar imagem, cor, opacidade, camada"),
        ("Textos e luzes", "X  L", "Texto no mapa, fonte de luz: clique põe, arrastar move"),
        ("Textos e luzes", "Botão direito, Delete", "No texto ou na luz: tamanho, cor, camada, excluir"),
        ("Textos e luzes", "[  ]  ou  Ctrl+Roda", "Letra ou alcance menor e maior"),
        ("Desenho", "A", "Voltar ao último pincel de armadilha"),
        ("Desenho", "1  2  3  5", "Largura do pincel ou da borracha"),
        ("Desenho", "[  ]  ou  Ctrl+Roda", "Diminuir e aumentar o pincel ou a borracha (até 20)"),
        ("Desenho", "Shift+Clique", "Linha reta do fim do último traço até o clique"),
        ("Desenho", "Shift+Arrastar", "Traço reto, deitado ou em pé"),
        ("Desenho", "Ctrl+Z / Ctrl+Y", "Desfazer / refazer"),
        ("Desenho", "Esc", "Desistir do traço em andamento"),
        ("Mouse", "Botão direito", "Apaga o destacado (numa cerca ou tesouro, um por vez)"),
        ("Mouse", "Direito numa porta", "A porta automática sai de vez (o Desfazer a traz)"),
        ("Mouse", "Direito no chão livre", "Menu da sala: mobiliar, limpar e terreno (na Borracha, apaga)"),
        ("Mouse", "Direito arrastado", "Apaga o que passar; no vazio (Sala, Corredor ou Borracha), o chão"),
        ("Mouse", "Roda", "Aproximar ou afastar no ponto do mouse"),
        ("Mouse", "Botão do meio ou Espaço", "Arrastar move a tela"),
        ("Vista", "H", "Ferramenta Mover (H de novo volta)"),
        ("Vista", "Setas, Home", "Mover a tela, mapa inteiro (Shift anda mais)"),
        ("Vista", "G", "Grade de referência no desenho"),
        ("Vista", "Ctrl+0, Ctrl++, Ctrl+−", "Ajustar, aproximar, afastar (a prévia, se o mouse estiver nela)"),
        ("Vista", "Ctrl+1 / 2 / 3", "Só desenho, lado a lado, só prévia"),
        ("Vista", "F4", "Mostrar ou ocultar a coluna da esquerda"),
        ("Vista", "F5", "Atualizar a prévia"),
        ("Vista", "F6", "Prévia em outra janela ou monitor"),
        ("Vista", "F1", "Esta ajuda"),
    ];

    public static KeyAction? Find(Keys keys, bool typing) =>
        Always.GetValueOrDefault(keys) ?? (typing ? null : OutsideFields.GetValueOrDefault(keys));

    /// <summary>O controle com o foco, descendo pelos contêineres (divisor, campos de número...).</summary>
    public static Control? Focused(ContainerControl root)
    {
        var control = root.ActiveControl;
        while (control is ContainerControl { ActiveControl: { } inner }) control = inner;
        return control;
    }

    /// <summary>Nestes, as letras e o Ctrl+Z são do próprio campo.</summary>
    public static bool IsTyping(Control? focused) =>
        focused is TextBoxBase or ComboBox or UpDownBase || focused?.Parent is UpDownBase;

    /// <summary>
    /// Se o desenho (ou a prévia) não deve puxar o foco só porque o mouse passou por cima: há um texto
    /// ou um número sendo digitado, ou uma lista aberta. Uma lista já fechada solta o foco; senão a
    /// letra de um pincel iria para ela e trocaria o visual do mapa.
    /// </summary>
    public static bool KeepsFocusOnHover(Control? focused) =>
        IsTyping(focused) && focused is not ComboBox { DropDownStyle: ComboBoxStyle.DropDownList, DroppedDown: false };
}
