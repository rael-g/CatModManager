// Cat Mod Manager — coverage report.
//
//     dotnet run scripts/RunCoverage.cs
//
// reportgenerator comes from the tool manifest and is restored below, so nothing has to be
// installed by hand.

using System.Diagnostics;

string root = FindRoot();
string temp = Path.Combine(Path.GetTempPath(), "CMM_Coverage");
string resultsDir = Path.Combine(temp, "results");
string reportDir = Path.Combine(temp, "report");

const string Assemblies =
    "+CatModManager.Core;+CatModManager.Ui;+CatModManager.VirtualFileSystem;+CatModManager.PluginSdk;+CmmPlugin.*";

try
{
    if (Directory.Exists(temp)) Directory.Delete(temp, true);
    Directory.CreateDirectory(resultsDir);

    Console.WriteLine("[1/3] Restoring tools...");
    Run("dotnet", "tool restore", root);

    Console.WriteLine("[2/3] Running tests...");

    // A red suite still produces coverage, and the numbers are still worth reading — but the report
    // scrolls the failure off the screen, so say it again at the end.
    bool green = Run("dotnet",
        $"test CatModManager.slnx --collect:\"XPlat Code Coverage\" --results-directory \"{resultsDir}\" --nologo -v quiet",
        root, throwOnFailure: false);

    string? xml = Directory
        .GetFiles(resultsDir, "coverage.cobertura.xml", SearchOption.AllDirectories)
        .FirstOrDefault();

    if (xml is null)
    {
        Console.Error.WriteLine("ERROR: the test run produced no coverage file.");
        return 1;
    }

    Console.WriteLine("[3/3] Generating report...");
    Directory.CreateDirectory(reportDir);
    Run("dotnet",
        $"reportgenerator -reports:\"{xml}\" -targetdir:\"{reportDir}\" " +
        $"-reporttypes:\"TextSummary;Html\" -assemblyfilters:\"{Assemblies}\" -filefilters:\"-*/tests/*\"",
        root);

    string summary = Path.Combine(reportDir, "Summary.txt");
    if (File.Exists(summary)) Console.Write(File.ReadAllText(summary));

    Console.WriteLine($"\nBrowsable report: {Path.Combine(reportDir, "index.html")}");

    if (!green)
    {
        Console.Error.WriteLine("\nWARNING: the suite is red. Coverage above counts lines a failing test walked.");
        return 1;
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: {ex.Message}");
    return 1;
}

return 0;

static bool Run(string exe, string args, string workDir, bool throwOnFailure = true)
{
    var psi = new ProcessStartInfo(exe, args) { WorkingDirectory = workDir, UseShellExecute = false };

    using var p = Process.Start(psi) ?? throw new Exception($"failed to start: {exe}");
    p.WaitForExit();

    if (p.ExitCode != 0 && throwOnFailure) throw new Exception($"'{exe} {args}' exited with code {p.ExitCode}");
    return p.ExitCode == 0;
}

static string FindRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "CatModManager.slnx"))) return dir.FullName;
        dir = dir.Parent!;
    }
    throw new Exception("CatModManager.slnx not found above the current directory.");
}
