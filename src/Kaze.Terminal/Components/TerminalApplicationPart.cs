namespace Kaze.Terminal;

internal abstract class TerminalApplicationPart(Application app)
{
    protected readonly Application app = app;

    protected TerminalUiState State => this.app.State;
}
