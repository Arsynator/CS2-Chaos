using CS2Chaos.Binds;

namespace CS2Chaos.Input;

/// <summary>
/// Whether a mouse button is held. The hooks don't see the mouse (CS2 reads raw input), so this asks Windows directly.
/// </summary>
public interface IPhysicalMouse
{
    /// <summary>True while <paramref name="button"/> (kind <see cref="InputKind.MouseButton"/>, 1-5) is down.</summary>
    bool IsDown(InputKey button);
}

/// <summary>
/// <see cref="IPhysicalMouse"/> through GetAsyncKeyState. It reports the physical buttons (not swapped by the
/// "switch primary button" setting), as CS2's raw input does. It also sees injected presses; the injector's
/// <see cref="IInjector.RepressButton"/> skips buttons it holds itself.
/// </summary>
public sealed class AsyncKeyStateMouse : IPhysicalMouse
{
    public bool IsDown(InputKey button)
    {
        if (button.Kind != InputKind.MouseButton) return false;
        int vk = button.Code switch
        {
            1 => 0x01, // VK_LBUTTON
            2 => 0x02, // VK_RBUTTON
            3 => 0x04, // VK_MBUTTON
            4 => 0x05, // VK_XBUTTON1
            5 => 0x06, // VK_XBUTTON2
            _ => 0,
        };
        return vk != 0 && (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
    }
}
