namespace CS2Chaos.Twitch;

public sealed record ChatMessage(string User, string Text);

public static class IrcParser
{
    public static ChatMessage? ParsePrivmsg(string line)
    {
        try
        {
            if (string.IsNullOrEmpty(line)) return null;
            var s = line.TrimEnd('\r', '\n');
            if (s.StartsWith('@'))
            {
                var sp = s.IndexOf(' ');
                if (sp < 0) return null;
                if (FromOtherChannel(s[1..sp])) return null;
                s = s[(sp + 1)..];
            }
            if (!s.StartsWith(':')) return null;
            var bang = s.IndexOf('!');
            var space = s.IndexOf(' ');
            if (bang < 2 || space < 0 || bang > space) return null;
            var user = s[1..bang].ToLowerInvariant();

            const string marker = " PRIVMSG ";
            if (!s.AsSpan(space).StartsWith(marker.AsSpan(), StringComparison.Ordinal)) return null;
            var textStart = s.IndexOf(" :", space + marker.Length, StringComparison.Ordinal);
            if (textStart < 0) return null;
            return new ChatMessage(user, s[(textStart + 2)..]);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Twitch Shared Chat: while channels share chat, messages sent in the other channels arrive here too, tagged with
    /// the channel they were sent in (source-room-id) next to this channel (room-id). Only this channel's viewers vote.
    /// </summary>
    private static bool FromOtherChannel(string tags)
    {
        string? room = null, source = null;
        foreach (var tag in tags.Split(';'))
        {
            var eq = tag.IndexOf('=');
            if (eq < 0) continue;
            var key = tag.AsSpan(0, eq);
            if (key.SequenceEqual("room-id")) room = tag[(eq + 1)..];
            else if (key.SequenceEqual("source-room-id")) source = tag[(eq + 1)..];
        }
        return !string.IsNullOrEmpty(source) && source != room;
    }

    public static bool IsPing(string line, out string payload)
    {
        payload = "";
        if (line is null) return false;
        var s = line.TrimEnd('\r', '\n');
        if (s == "PING") return true;
        if (!s.StartsWith("PING ", StringComparison.Ordinal)) return false;
        payload = s[5..];
        return true;
    }
}
