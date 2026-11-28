using System.ComponentModel;

namespace DungeonPainter.App;

/// <summary>
/// Um campo de número. Ler <see cref="NumericUpDown.Value"/> no meio da digitação valida o texto pela
/// metade e o reescreve (o "4" de "45" viraria 12, o mínimo da altura, e cortaria o mapa). Por isso
/// quem lê sozinho (a prévia, o relógio, a barra de status) usa <see cref="Committed"/>, que só muda
/// quando o valor é confirmado: Enter, Tab, sair do campo, as setas ou o próprio programa.
/// </summary>
internal sealed class NumberField : NumericUpDown
{
    [Browsable(false)]
    public int Committed { get; private set; }

    /// <summary>Mostra um valor vindo do programa; o que estivesse sendo digitado é descartado.</summary>
    public void ShowValue(int value)
    {
        UserEdit = false; // senão o campo leria o texto pendente por cima do valor novo
        Value = Math.Clamp(value, (int)Minimum, (int)Maximum);
        UpdateEditText();
    }

    /// <summary>Confirma o que está digitado: só quando o usuário dá um comando que depende disso.</summary>
    public void Commit() => _ = Value;

    protected override void OnValueChanged(EventArgs e)
    {
        Committed = (int)base.Value;
        base.OnValueChanged(e);
    }

    // A roda sobre um campo que só está sob o ponteiro (rolando a página) mudaria o mapa sem querer.
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (ContainsFocus) base.OnMouseWheel(e);
    }
}
