using System;
using System.Collections.Generic;
using CatModManager.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// One remembered answer, as the manager lists it: which path it rules over and what it says.
///
/// Discard deletes files with nobody watching, so a rule that cannot be read back and changed is
/// the worst kind of invisible state. This row is what makes it readable.
/// </summary>
public partial class DecisionRow : ObservableObject
{
    public string RelPath { get; }

    /// <summary>The path as it reads to somebody who did not write the rule.</summary>
    public string Scope => $"{RelPath} and everything under it";

    public static IReadOnlyList<FileDisposition> Dispositions { get; } =
        (FileDisposition[])Enum.GetValues(typeof(FileDisposition));

    private readonly Action<DecisionRow> _changed;

    [ObservableProperty] private FileDisposition _disposition;

    public DecisionRow(FileDecision decision, Action<DecisionRow> changed)
    {
        RelPath      = decision.RelPath;
        _disposition = decision.Disposition;
        _changed     = changed;
    }

    partial void OnDispositionChanged(FileDisposition value) => _changed(this);
}
