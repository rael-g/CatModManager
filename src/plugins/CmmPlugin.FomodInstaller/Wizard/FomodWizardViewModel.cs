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
    /// Selects what the preset chose. False when something could not be found, with what was
    /// found selected all the same.
    /// </summary>
    public bool ApplyPreset(FomodPreset preset)
    {
        var allFound = true;

        for (int s = 0; s < preset.Steps.Count; s++)
        {
            var chosenStep = preset.Steps[s];
            if (chosenStep.Groups.Count == 0) continue;
            if (Find(_config.InstallSteps, s, chosenStep.Name, x => x.Name) is not { } step)
            {
                allFound = false;
                continue;
            }

            for (int g = 0; g < chosenStep.Groups.Count; g++)
            {
                var chosenGroup = chosenStep.Groups[g];
                if (Find(step.Groups, g, chosenGroup.Name, x => x.Name) is not { } group)
                {
                    allFound = false;
                    continue;
                }

                var set = new HashSet<string>();
                foreach (var option in chosenGroup.Options)
                {
                    if (Find(group.Plugins, option.Index, option.Name, x => x.Name) is { } plugin) set.Add(plugin.Name);
                    else allFound = false;
                }

                if (chosenGroup.Options.Count == 0 &&
                    group.Type is not (GroupType.SelectAny or GroupType.SelectAtMostOne))
                    allFound = false;
                else if (set.Count > 0 || chosenGroup.Options.Count == 0)
                    Selections[GroupKey(step, group)] = set;
            }
        }

        _currentStepIndex = VisibleStepIndices.FirstOrDefault();
        return allFound;
    }

    /// <summary>What is selected, in the format <see cref="ApplyPreset"/> reads.</summary>
    public FomodPreset Chosen()
    {
        var visible = VisibleStepIndices.ToHashSet();

        return new FomodPreset
        {
            Steps = _config.InstallSteps.Select((step, index) => new FomodPresetStep
            {
                Name = step.Name,
                Groups = !visible.Contains(index) ? [] : step.Groups.Select(group => new FomodPresetGroup
                {
                    Name = group.Name,
                    Options = group.Plugins
                        .Select((plugin, position) => new FomodPresetOption(position, plugin.Name))
                        .Where(option => GetSelection(step, group).Contains(option.Name))
                        .ToList(),
                }).ToList(),
            }).ToList(),
        };
    }

    /// <summary>The one at the position if the name agrees, else the only one with the name.</summary>
    private static T? Find<T>(IReadOnlyList<T> items, int position, string name, System.Func<T, string> nameOf)
        where T : class
    {
        bool Named(T item) =>
            string.Equals(nameOf(item).Trim(), name.Trim(), System.StringComparison.OrdinalIgnoreCase);

        if (position >= 0 && position < items.Count && Named(items[position])) return items[position];

        var named = items.Where(Named).Take(2).ToList();
        return named.Count == 1 ? named[0] : null;
    }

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
