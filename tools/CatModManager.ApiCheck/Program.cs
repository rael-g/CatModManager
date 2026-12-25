using CatModManager.ApiCheck;

if (args.Length is < 1 or > 2 || args.Length == 2 && args[1] != "--update")
{
    Console.Error.WriteLine("usage: ApiCheck <recorded api> [--update]");
    return 2;
}

var (surface, pluginsImplement, unmarked) = ApiReader.Sdk();
var recorded = File.Exists(args[0]) ? File.ReadAllText(args[0]) : null;
var (passed, says, record) = ApiCheckCommand.Run(recorded, surface, pluginsImplement, unmarked, args.Length == 2);

foreach (var line in says) Console.WriteLine(line);
if (record != null) File.WriteAllText(args[0], record);
return passed ? 0 : 1;
