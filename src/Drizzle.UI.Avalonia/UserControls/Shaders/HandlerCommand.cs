namespace Drizzle.UI.Avalonia.UserControls.Shaders;

internal enum HandlerCommand
{
    Start,
    Pause,
    Stop,
    Update,
    // Resolution scale / frame rate / metrics changed.
    Configure,
    Dispose
}
