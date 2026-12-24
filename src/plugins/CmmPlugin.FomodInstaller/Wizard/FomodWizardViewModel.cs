using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CatModManager.PluginSdk;
using CmmPlugin.FomodInstaller.Models;

namespace CmmPlugin.FomodInstaller.Wizard;

/// <summary>
/// State machine for the FOMOD installation wizard.
/// One step at a time, supports Single/Multi-select groups.
/// </summary>
public class FomodWizardViewModel
{
    private readonly FomodModuleConfig _config;
    private int _currentStepIndex;

    public string ModuleName => _config.ModuleName;

    /// <summary>
    /// Steps the current choices actually lead through, in order.
    ///
    /// A step's <c>visible</c> condition tests flags that earlier steps set, so this is evaluated
    /// forwards: a step is reachable only if the flags accumulated from the reachable steps before
    /// it satisfy its condition — and only a reachable step contributes its own flags. That is what
    /// makes one option skip the thirty steps after it, and what makes un-choosing it bring them
    /// back. Every step was previously shown unconditionally.
    /// </summary>
    public IReadOnlyList<int> VisibleStepIndices
    {
        get
        {
            var visible = new List<int>();
            var flags   = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < _config.InstallSteps.Count; i++)
            {
                var step = _config.InstallSteps[i];
                if (step.VisibleWhen != null && !step.VisibleWhen.IsSatisfiedBy(flags)) continue;

                visible.Add(i);

                foreach (var group in step.Groups)
                {
                    var selected = GetSelection(step, group);
                    foreach (var plugin in group.Plugins.Where(p => selected.Contains(p.Name)))
                        foreach (var flag in plugin.ConditionalFlags)
                            flags[flag.Flag] = flag.Value;
                }
            }

            return visible;
        }
    }

    public int TotalSteps => VisibleStepIndices.Count;

    /// <summary>Position among the visible steps, which is the only numbering the user can see.</summary>
    public int CurrentStepNumber => VisibleStepIndices.ToList().IndexOf(_currentStepIndex) + 1;

    public FomodInstallStep? CurrentStep =>
        _currentStepIndex >= 0 && _currentStepIndex < _config.InstallSteps.Count
            ? _config.InstallSteps[_currentStepIndex]
            : null;

    /// <summary>Selection state per group: groupName -> set of selected plugin names.</summary>
    public Dictionary<string, HashSet<string>> Selections { get; } = new();

    public bool CanGoBack => VisibleStepIndices.Any(i => i < _currentStepIndex);
    public bool CanGoNext => VisibleStepIndices.Any(i => i > _currentStepIndex);
    public bool IsLastStep => !CanGoNext;

    public FomodWizardViewModel(FomodModuleConfig config)
    {
        _config = config;
        ApplyDefaults();

        _currentStepIndex = VisibleStepIndices.FirstOrDefault();
    }

    private void ApplyDefaults()
    {
        foreach (var step in _config.InstallSteps)
        {
            foreach (var group in step.Groups)
            {
                var key = GroupKey(step, group);
                var defaultSet = new HashSet<string>(
                    group.Plugins.Where(p => p.IsDefault || group.Type == GroupType.SelectAll)
                                 .Select(p => p.Name));

                if (defaultSet.Count == 0 && group.Plugins.Count > 0 &&
                    group.Type is GroupType.SelectExactlyOne or GroupType.SelectAtLeastOne)
                    defaultSet.Add(group.Plugins[0].Name);

                Selections[key] = defaultSet;
            }
        }
    }

    public void GoNext()
    {
        foreach (var i in VisibleStepIndices)
            if (i > _currentStepIndex) { _currentStepIndex = i; return; }
    }

    public void GoBack()
    {
        int? previous = null;
        foreach (var i in VisibleStepIndices)
        {
            if (i >= _currentStepIndex) break;
            previous = i;
        }
        if (previous.HasValue) _currentStepIndex = previous.Value;
    }

    /// <summary>
    /// Replaces the default selections with those of the preset. False, with the defaults
    /// untouched, when the preset does not fit this installer.
    /// </summary>
    public bool ApplyPreset(FomodPreset preset)
    {
        if (preset.Steps.Count > _config.InstallSteps.Count) return false;

        var chosen = new Dictionary<string, HashSet<string>>();

        for (int s = 0; s < preset.Steps.Count; s++)
        {
            var step = _config.InstallSteps[s];
            var presetStep = preset.Steps[s];
            if (!SameName(presetStep.Name, step.Name) || presetStep.Groups.Count > step.Groups.Count) return false;

            for (int g = 0; g < presetStep.Groups.Count; g++)
            {
                var group = step.Groups[g];
                var presetGroup = presetStep.Groups[g];
                if (!SameName(presetGroup.Name, group.Name)) return false;

                if (presetGroup.Options.Any(o =>
                        o.Index < 0 || o.Index >= group.Plugins.Count || !SameName(o.Name, group.Plugins[o.Index].Name)))
                    return false;

                if (presetGroup.Options.Count > 0)
                    chosen[GroupKey(step, group)] = presetGroup.Options.Select(o => group.Plugins[o.Index].Name).ToHashSet();
            }
        }

        foreach (var (key, set) in chosen)
            Selections[key] = set;
        return true;
    }

    private static bool SameName(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), System.StringComparison.OrdinalIgnoreCase);

    public HashSet<string> GetSelection(FomodInstallStep step, FomodGroup group)
    {
        var key = GroupKey(step, group);
        if (!Selections.TryGetValue(key, out var set))
        {
            set = new HashSet<string>();
            Selections[key] = set;
        }
        return set;
    }

    public void TogglePlugin(FomodInstallStep step, FomodGroup group, FomodPlugin plugin)
    {
        var set = GetSelection(step, group);
        switch (group.Type)
        {
            case GroupType.SelectExactlyOne:
            case GroupType.SelectAtMostOne:
                set.Clear();
                set.Add(plugin.Name);
                break;
            case GroupType.SelectAll:
                break;
            default:
                if (!set.Remove(plugin.Name))
                    set.Add(plugin.Name);
                break;
        }
    }

    /// <summary>
    /// What the user's selections add up to: the required files first, then the chosen options in
    /// the order their steps were walked.
    /// </summary>
    public FileMapping BuildFileMapping()
    {
        var mapping = new FileMapping();

        foreach (var f in _config.RequiredInstallFiles)
            AddFilesToMapping(mapping, f);

        var flags = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);

        foreach (var i in VisibleStepIndices)
        {
            var step = _config.InstallSteps[i];
            foreach (var group in step.Groups)
            {
                var selected = GetSelection(step, group);
                foreach (var plugin in group.Plugins.Where(p => selected.Contains(p.Name)))
                {
                    foreach (var f in plugin.Files)
                        AddFilesToMapping(mapping, f);
                    foreach (var flag in plugin.ConditionalFlags)
                        flags[flag.Flag] = flag.Value;
                }
            }
        }

        foreach (var conditional in _config.ConditionalInstalls)
        {
            if (conditional.When != null && !conditional.When.IsSatisfiedBy(flags)) continue;
            foreach (var f in conditional.Files)
                AddFilesToMapping(mapping, f);
        }

        return mapping;
    }

    private static void AddFilesToMapping(FileMapping mapping, FomodInstallFile file) =>
        mapping.Add(file.Source ?? "", file.Destination ?? "");

    /// <summary>
    /// Identity of a group, by position rather than by name.
    ///
    /// The step's name is optional in the FOMOD format, and authoring tools leave it blank freely:
    /// "My Little Nanako 3" (Fallout 4, Nexus 49813) has 43 steps all named "". Keying on
    /// "{step.Name}::{group.Name}" then collapsed those 43 groups onto 14 keys — one key,
    /// '::Eyelashes - Below', was shared by 14 different steps. Every step sharing a key shared its
    /// selection state and, because the same string is the RadioButton GroupName, its radio group
    /// too: choosing in one step cleared the others, and the install silently applied a single
    /// choice where fourteen were meant. Position is the only identity the format guarantees.
    /// </summary>
    public string GroupKey(FomodInstallStep step, FomodGroup group)
    {
        int stepIdx  = _config.InstallSteps.IndexOf(step);
        int groupIdx = stepIdx >= 0 ? _config.InstallSteps[stepIdx].Groups.IndexOf(group) : -1;
        return $"{stepIdx}::{groupIdx}::{group.Name}";
    }
}
