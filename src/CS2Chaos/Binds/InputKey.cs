namespace CS2Chaos.Binds;

public enum InputKind { Key, MouseButton, Wheel }

/// <summary>
/// A physical input. Key: set-1 scan code, extended keys OR'd with 0xE000.
/// MouseButton: 1-5. Wheel: +1 up, -1 down.
/// </summary>
public readonly record struct InputKey(InputKind Kind, int Code)
{
    public static InputKey Scan(int code) => new(InputKind.Key, code);
    public static InputKey Mouse(int button) => new(InputKind.MouseButton, button);
    public static InputKey WheelUp => new(InputKind.Wheel, 1);
    public static InputKey WheelDown => new(InputKind.Wheel, -1);
}
