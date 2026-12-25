using System.ComponentModel;

namespace CatModManager.PluginSdk;

/// <summary>
/// A program the user launches from CMM. Changes are not saved until
/// <see cref="IModManagerState.SaveTools"/> is called.
/// </summary>
[ImplementedBy(ImplementedBy.Cmm)]
public interface IExternalTool : INotifyPropertyChanged
{
    string Name              { get; set; }

    /// <summary>A path to an executable, or a bare command looked up in PATH.</summary>
    string ExecutablePath    { get; set; }

    string Arguments         { get; set; }
    bool   MountBeforeLaunch { get; set; }

    /// <summary>Whether it is offered in every game.</summary>
    bool   IsGlobal          { get; set; }
}
