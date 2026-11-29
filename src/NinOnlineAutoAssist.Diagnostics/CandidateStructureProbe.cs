using System.Diagnostics;
using System.Text.Json;
using Microsoft.Diagnostics.Runtime;

namespace NinOnlineAutoAssist.Diagnostics;

/// <summary>Read-only inspection of explicitly supplied schema candidates; no profile or input approval.</summary>
public static class CandidateStructureProbe
{
    public static int Run(int pid, string character, string rootsName, string globalsName,
        string playersName, string indexName, string nameField, string buffsName, string targetName, string mapName)
    {
        using var process = Process.GetProcessById(pid);
        if (process.ProcessName != "NinOnline" || string.IsNullOrWhiteSpace(character))
            throw new InvalidOperationException("Expected NinOnline and explicit character");
        using var target = DataTarget.AttachToProcess(pid, suspend: false);
        using var runtime = target.ClrVersions.Single().CreateRuntime();
        var module = runtime.EnumerateModules().Single(m => Path.GetFileName(m.Name) == "NinOnline.dll");
        var domain = runtime.AppDomains.Single();
        var roots = module.GetTypeByName(rootsName) ?? throw new InvalidOperationException("Root type not found");
        var globals = module.GetTypeByName(globalsName) ?? throw new InvalidOperationException("Global type not found");
        var index = globals.GetStaticFieldByName(indexName)?.Read<int>(domain) ?? -1;
        var players = roots.GetStaticFieldByName(playersName)?.ReadObject(domain);
        if (players is not { IsArray: true } || index <= 0 || index >= players.Value.AsArray().Length)
            throw new InvalidOperationException("Local index/array unavailable");
        var actor = players.Value.AsArray().GetObjectValue(index);
        if (actor.IsNull || actor.ReadStringField(nameField, 64) != character)
            throw new InvalidOperationException("Local index does not match confirmed character");
        static object? Fields(ClrType? type) => type?.Fields.Select(f => new { f.Name, Type = f.Type?.Name }).ToArray();
        var buff = actor.ReadObjectField(buffsName);
        var selected = globals.GetStaticFieldByName(targetName)?.ReadObject(domain);
        var map = roots.GetStaticFieldByName(mapName)?.ReadObject(domain);
        var actorIntArrays = actor.Type!.Fields.Where(f => f.Type?.Name == "System.Int32[]")
            .Select(f => {
                try {
                    var a = f.ReadObject(actor.Address, false);
                    return a.IsArray && a.AsArray().Length is > 0 and <= 16
                        ? new { f.Name, Values = a.AsArray().ReadValues<int>(0, a.AsArray().Length) } : null;
                } catch { return null; }
            }).Where(x => x is not null).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            LocalIndex = index, BuffArrayLength = buff.IsArray ? buff.AsArray().Length : -1,
            ActorIntArrays = actorIntArrays,
            ActorArrayCandidates = actor.Type.Fields.Where(f => f.Type?.IsArray == true &&
                f.Type.ComponentType?.Fields.Any(c => c.Type?.Name == "System.String") == true)
                .Select(f => {
                    try {
                        var array = f.ReadObject(actor.Address, false);
                        return new { f.Name, Type = f.Type?.Name,
                            Length = array.IsArray ? array.AsArray().Length : -1,
                            Fields = f.Type?.ComponentType?.Fields.Select(c => new { c.Name, Type = c.Type?.Name }).ToArray() };
                    } catch { return null; }
                }).Where(x => x is not null).ToArray(),
            RootIntegers = roots.StaticFields.Where(f => f.Type?.Name == "System.Int32" && f.IsInitialized(domain))
                .Select(f => { try { return new { f.Name, Value = f.Read<int>(domain) }; }
                    catch { return null; } }).Where(x => x is not null).ToArray(),
            GlobalBooleans = globals.StaticFields.Where(f => f.Type?.Name == "System.Boolean" && f.IsInitialized(domain))
                .Select(f => { try { return new { f.Name, Value = f.Read<bool>(domain) }; }
                    catch { return null; } }).Where(x => x is not null).ToArray(),
            BuffFields = Fields(buff.Type?.ComponentType),
            BuffEntries = buff.IsArray && buff.Type?.ComponentType?.IsValueType == false ? Enumerable.Range(0, Math.Min(buff.AsArray().Length, 256))
                .Select(i => buff.AsArray().GetObjectValue(i)).Where(o => !o.IsNull)
                .Select(o => new { Strings = o.Type?.Fields.Where(f => f.Type?.Name == "System.String")
                        .Select(f => new { f.Name, Value = o.ReadStringField(f.Name!, 80) }).ToArray(),
                    Integers = o.Type?.Fields.Where(f => f.Type?.Name == "System.Int32")
                        .Select(f => new { f.Name, Value = f.Read<int>(o.Address, false) }).ToArray() }).ToArray() : null,
            SelectedIsNull = selected is null || selected.Value.IsNull,
            SelectedAddress = selected is { IsNull: false } addressObject ? $"0x{addressObject.Address:X}" : null,
            SelectedFields = Fields(selected?.Type),
            SelectedIntegers = selected is { IsNull: false } obj ? obj.Type?.Fields
                .Where(f => f.Type?.Name == "System.Int32")
                .Select(f => new { f.Name, f.Offset, Value = f.Read<int>(obj.Address, false) }).ToArray() : null,
            MapFields = Fields(map?.Type),
            MapIntegers = map is { IsNull: false } mapObject ? mapObject.Type?.Fields
                .Where(f => f.Type?.Name == "System.Int32")
                .Select(f => { try { return new { f.Name, Value = f.Read<int>(mapObject.Address, false) }; }
                    catch { return null; } }).Where(x => x is not null).ToArray() : null,
            Warning = "Candidates only; no target/buff semantics or input approved."
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}
