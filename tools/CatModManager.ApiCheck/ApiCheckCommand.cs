namespace CatModManager.ApiCheck;

public static class ApiCheckCommand
{
    private const string Update = "eng/api.sh --update";

    /// <param name="recorded">The recorded API, or null when nothing was recorded yet.</param>
    /// <param name="update">Whether the current API is to be recorded.</param>
    /// <param name="published">Whether the current API is being published, and so has to be the recorded one.</param>
    /// <returns>Whether it passes, what to say, and what to record, if anything.</returns>
    public static (bool Passed, IReadOnlyList<string> Says, string? Record) Run(
        string? recorded, ApiSurface current, IReadOnlySet<string> pluginsImplement,
        IReadOnlyList<string> unmarked, bool update,
        bool published = false)
    {
        if (unmarked.Count > 0)
        {
            return (false,
                unmarked.Select(name => $"{name}: mark it with [ImplementedBy], saying who implements it").ToList(),
                null);
        }

        if (recorded == null)
        {
            return update
                ? (true, [$"Recorded the API of the SDK {current.Version}."], current.Write())
                : (false, [$"No API of the SDK is recorded. Run {Update}."], null);
        }

        var baseline = ApiSurface.Parse(recorded);
        if (published && baseline.Write() != current.Write())
        {
            return (false,
                [$"The API being published is not the recorded one. Run {Update}, commit it, and publish that."], null);
        }

        if (current.Version < baseline.Version)
        {
            return (false,
                [$"The SDK is {current.Version}, lower than the recorded {baseline.Version}. Raise PluginSdkVersion in Directory.Build.props."],
                null);
        }

        var breaks = ApiComparison.Breaks(baseline, current, pluginsImplement);
        if (breaks.Count > 0 && !ApiComparison.SaysItBreaks(baseline.Version, current.Version))
        {
            return (false,
            [
                $"The SDK breaks what was made for {baseline.Version}, and its version, {current.Version}, does not say so:",
                .. breaks.Select(b => "  " + b),
                $"Undo it, or raise PluginSdkVersion in Directory.Build.props to {ApiComparison.NextBreaking(baseline.Version)} and run {Update}.",
            ], null);
        }

        return update
            ? (true, [$"Recorded the API of the SDK {current.Version}."], current.Write())
            : (true, [$"The API of the SDK {current.Version} is compatible with the recorded {baseline.Version}."], null);
    }
}
