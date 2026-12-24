using System;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <summary>Exports whatever profile the session has open.</summary>
public sealed class RecipeExportAdapter(AppSessionState session, RecipeExporter exporter) : IRecipeExport
{
    public Task<IExportDraft> ExamineAsync(CancellationToken cancellation) =>
        session.ReadProfileSnapshot?.Invoke() is { } profile
            ? exporter.ExamineAsync(profile, cancellation)
            : Task.FromException<IExportDraft>(new InvalidOperationException("Open a game first."));
}
