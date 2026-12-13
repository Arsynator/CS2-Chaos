namespace CS2Chaos.Core;

/// <summary>
/// A mistake the user can fix (wrong order of setup steps, a key that is taken, a change that must wait). The web
/// layer answers 400 with the message; it is an <see cref="InvalidOperationException"/> so callers that don't care
/// still see a normal failure.
/// </summary>
public sealed class UserInputException : InvalidOperationException
{
    public UserInputException(string message) : base(message) { }
}
