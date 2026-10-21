// Load the published package itself, rather than the project-reference build.
// This catches an incompatible runtime DLL copied over the hardware library's dependencies.
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

if(args.Length!=1)throw new ArgumentException("Expected an agent package directory");
var assemblyPath=Path.Combine(Path.GetFullPath(args[0]),"DeckPanel.Agent.dll");
using(var deps=JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(assemblyPath,"deps.json"))))
{
    var mismatches=new List<string>();
    foreach(var target in deps.RootElement.GetProperty("targets").EnumerateObject())
    foreach(var library in target.Value.EnumerateObject())
    {
        if(!library.Value.TryGetProperty("runtime",out var files))continue;
        foreach(var file in files.EnumerateObject())
        {
            if(!file.Value.TryGetProperty("assemblyVersion",out var version))continue;
            var path=Path.Combine(Path.GetDirectoryName(assemblyPath)!,Path.GetFileName(file.Name));
            if(!File.Exists(path)){mismatches.Add(Path.GetFileName(path)+": missing");continue;}
            var parsed=Version.Parse(version.GetString()!);var expected=new Version(parsed.Major,parsed.Minor,Math.Max(0,parsed.Build),Math.Max(0,parsed.Revision));var actual=AssemblyName.GetAssemblyName(path).Version;
            if(actual!=expected)mismatches.Add(Path.GetFileName(path)+$": expected {expected}, actual {actual}");
        }
    }
    if(mismatches.Count>0){Console.WriteLine(JsonSerializer.Serialize(new{DependencyErrors=mismatches}));Environment.ExitCode=3;return;}
}
using var context=new PackageContext(assemblyPath);
var assembly=context.LoadFromAssemblyPath(assemblyPath);
var type=assembly.GetType("DeckPanel.Agent.Metrics.LhmMetricsSource",throwOnError:true)!;
using var source=(IDisposable)Activator.CreateInstance(type)!;
type.GetMethod("Sample")!.Invoke(source,null);Thread.Sleep(1200);
var sample=type.GetMethod("Sample")!.Invoke(source,null)!;
var info=type.GetMethod("GetInfo")!.Invoke(source,null)!;
var cpuName=(string?)info.GetType().GetProperty("CpuName")!.GetValue(info);
var warnings=((IEnumerable<string>)type.GetProperty("Warnings")!.GetValue(source)!).ToArray();
var values=(IReadOnlyDictionary<string,double?>)sample.GetType().GetProperty("Values")!.GetValue(sample)!;
Console.WriteLine(JsonSerializer.Serialize(new { Cpu=cpuName,Values=values.Where(v=>v.Key.StartsWith("cpu.") || v.Key=="ram.used" || v.Key=="disk.temp").ToDictionary(),Warnings=warnings }));
if(string.IsNullOrWhiteSpace(cpuName) || values.GetValueOrDefault("cpu.load") is null)Environment.ExitCode=2;

sealed class PackageContext(string mainAssembly) : AssemblyLoadContext(isCollectible:true), IDisposable
{
    private readonly AssemblyDependencyResolver _resolver=new(mainAssembly);
    protected override Assembly? Load(AssemblyName name)=>_resolver.ResolveAssemblyToPath(name) is { } path?LoadFromAssemblyPath(path):null;
    protected override nint LoadUnmanagedDll(string name)=>_resolver.ResolveUnmanagedDllToPath(name) is { } path?LoadUnmanagedDllFromPath(path):0;
    public void Dispose()=>Unload();
}
