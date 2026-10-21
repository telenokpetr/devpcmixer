namespace DeckPanel.Core.Models;

public sealed record ScreensaverArguments(string Mode, long Parent = 0)
{
    public static ScreensaverArguments Parse(string[] args)
    {
        if (args.Length == 0) return new("configure");
        var pieces = args[0].ToLowerInvariant().Split(':', 2);
        if (pieces[0] is "/s" or "-s") return new("show");
        if (pieces[0] is "/c" or "-c") return new("configure");
        if (pieces[0] is "/p" or "-p")
        {
            var handle = pieces.Length > 1 ? pieces[1] : args.ElementAtOrDefault(1);
            if (long.TryParse(handle, out var parent) && parent > 0) return new("preview", parent);
        }
        return new("invalid");
    }
}
