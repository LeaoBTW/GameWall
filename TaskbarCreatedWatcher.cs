using System.Runtime.InteropServices;

namespace GameWall;

/// <summary>Janela invisível que recebe o aviso "TaskbarCreated", enviado quando o Explorer reinicia.</summary>
sealed class TaskbarCreatedWatcher : NativeWindow, IDisposable
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string msg);

    readonly uint message = RegisterWindowMessage("TaskbarCreated");
    readonly Action onRestart;

    public TaskbarCreatedWatcher(Action onRestart)
    {
        this.onRestart = onRestart;
        CreateHandle(new CreateParams { Caption = "MuralDeJogos.Explorer" }); // janela de topo invisível
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == message) onRestart();
        base.WndProc(ref m);
    }

    public void Dispose() => DestroyHandle();
}
