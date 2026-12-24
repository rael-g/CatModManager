using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using CatModManager.Theme;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>What an install asks before it lands on a mod that is already there.</summary>
public static class UpdateQuestions
{
    public static Task<SameNameAnswer> SameNameAsync(Window owner, SameNameQuestion question) =>
        new CmmDialog<SameNameAnswer>("Install", CmmAsk.Heading(
                $"\"{question.ModName}\" is already installed",
                $"Installed version: {question.Version}\nPackage: {question.Package}\n\n" +
                "Update replaces it. Join copies the package over it and deletes nothing."))
            .Choice("Cancel", SameNameAnswer.Cancel)
            .Choice("Install beside", SameNameAnswer.Beside)
            .Choice("Join", SameNameAnswer.Join)
            .Primary("Update", SameNameAnswer.Update)
            .Dismissed(SameNameAnswer.Cancel)
            .ShowAsync(owner);

    public static Task<bool> JoinedUpdateAsync(Window owner, JoinedUpdateQuestion question) =>
        CmmAsk.ConfirmAsync(owner, $"Update \"{question.ModName}\"?",
            "The new version replaces everything, including what was joined to this mod. " +
            "Join these again afterwards:\n\n" + string.Join("\n", question.Joined.Select(name => "• " + name)),
            confirmLabel: "Update", windowTitle: "Update");
}
