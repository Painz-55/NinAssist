using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NinOnlineAutoAssist.Live;

/// <summary>Data-only compatibility feed. A signed mapping never bypasses live read invariants.</summary>
public static class SignedProfileCatalog
{
    public const string FeedUrl = "https://raw.githubusercontent.com/Painz-55/NinAssist/main/compatibility/profiles.json";
    public const string PublicKey = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEqyxEIXbJaWxmyaldzpR94Rf4uURa
        11hsxWnZljnORHzLXlTGn4xaM1OtGFgCFC5Tim6+U0/y4T/cXTefRhuEiA==
        -----END PUBLIC KEY-----
        """;

    private static readonly string[] RequiredNames =
    [
        "Id", "Sha256", "CommonSha256", "Roots", "Globals", "Players", "LocalIndex",
        "Name", "Map", "PixelX", "PixelY", "Facing", "Vitals", "MaxVitals", "Running",
        "Buffs", "BuffActive", "BuffName", "BuffDuration", "MapRoot", "MapIdentity", "Tiles", "Projectiles"
    ];
    private static readonly string[] CastNames = ["GlobalSpell", "GlobalStart", "GameClock", "PlayerSpell", "PlayerEnd"];
    private static readonly string[] TargetNames = ["GlobalObject", "Kind", "Index"];
    private static readonly Regex FieldName = new("^[A-Za-z_][A-Za-z0-9_`.+]{0,200}$", RegexOptions.CultureInvariant);

    public static GameMemoryProfile? VerifyAndSelect(byte[] payload, byte[] signature, string publicKey,
        string gameHash, string commonHash)
    {
        if (payload.Length is < 2 or > 65536 || signature.Length is < 64 or > 256) throw new InvalidOperationException("Invalid profile feed size");
        using var key = ECDsa.Create();
        key.ImportFromPem(publicKey);
        if (!key.VerifyData(payload, signature, HashAlgorithmName.SHA256)) throw new CryptographicException("Profile feed signature invalid");
        using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 10 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.GetProperty("schema").GetInt32() != 1)
            throw new InvalidOperationException("Unsupported profile schema");
        var profiles = root.GetProperty("profiles");
        if (profiles.ValueKind != JsonValueKind.Array || profiles.GetArrayLength() > 32)
            throw new InvalidOperationException("Invalid profile list");
        GameMemoryProfile? match = null;
        foreach (var element in profiles.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("Invalid profile");
            var candidateGame = element.GetProperty("Sha256").GetString();
            var candidateCommon = element.GetProperty("CommonSha256").GetString();
            if (!IsHash(candidateGame) || !IsHash(candidateCommon)) throw new InvalidOperationException("Invalid fingerprint");
            if (!string.Equals(candidateGame, gameHash, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(candidateCommon, commonHash, StringComparison.OrdinalIgnoreCase)) continue;
            if (match is not null) throw new InvalidOperationException("Ambiguous signed profile");
            foreach (var name in RequiredNames)
            {
                var value = element.GetProperty(name).GetString();
                if (string.IsNullOrWhiteSpace(value) || value.Length > 200 ||
                    (name is not ("Id" or "Sha256" or "CommonSha256") && !FieldName.IsMatch(value)))
                    throw new InvalidOperationException($"Invalid profile field {name}");
            }
            var cast = element.GetProperty("CastTiming");
            if (cast.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("Missing cast mapping");
            foreach (var name in CastNames) RequireField(cast, name);
            var selected = element.GetProperty("SelectedTarget");
            if (selected.ValueKind == JsonValueKind.Object)
            {
                foreach (var name in TargetNames) RequireField(selected, name);
                if (selected.GetProperty("PlayerKind").GetInt32() is < 0 or > 16) throw new InvalidOperationException("Invalid target kind");
                // Existing signed profiles retain a legacy index; new typed-target profiles may omit it.
                var legacyIndex = element.GetProperty("SelectedIndex");
                if (legacyIndex.ValueKind != JsonValueKind.Null) RequireField(element, "SelectedIndex");
            }
            else if (selected.ValueKind == JsonValueKind.Null) RequireField(element, "SelectedIndex");
            else throw new InvalidOperationException("Invalid target schema");
            var village = element.GetProperty("Village");
            if (village.ValueKind != JsonValueKind.Null) RequireField(element, "Village");
            // A publisher must explicitly mark a passively validated mapping as safe for keyboard dispatch.
            _ = element.GetProperty("ActuationValidated").GetBoolean();
            var trial = element.TryGetProperty("ExperimentalTrial", out var trialFlag) && trialFlag.GetBoolean();
            if (trial && (element.GetProperty("ActuationValidated").GetBoolean() ||
                !element.GetProperty("Id").GetString()!.StartsWith("LOCAL TRIAL ", StringComparison.Ordinal)))
                throw new InvalidOperationException("Invalid local trial profile");
            _ = element.GetProperty("MapIdentityInRoots").GetBoolean();
            var actions = element.GetProperty("ValidatedInputKinds");
            if (actions.ValueKind != JsonValueKind.Array || actions.GetArrayLength() > 8 ||
                actions.EnumerateArray().Any(a => a.ValueKind != JsonValueKind.String ||
                    a.GetString() is not ("Turning" or "Punish" or "Attack" or "Tool" or "Follow" or "Stamina" or "CastTurning" or "TargetMemory")))
                throw new InvalidOperationException("Invalid approved input list");
            if (actions.EnumerateArray().Select(a => a.GetString()).Distinct().Count() != actions.GetArrayLength())
                throw new InvalidOperationException("Duplicate approved input kind");
            var targetTrial = trial && gameHash == "8A163FC3D8FA13CCB3AA1FBABD9D1EBA1C829FBAE4ED14CC05AC688CAD328D50" &&
                commonHash == "43B99E8E93F063DFA1239978C7B41C51520E765CAB8D21499160FCA14CD01F62" &&
                (actions.GetArrayLength() == 1 && actions[0].GetString() == "TargetMemory" &&
                 element.GetProperty("PunishComboValidated").GetBoolean() == false &&
                 element.GetProperty("ValidatedAttackModes").GetArrayLength() == 0 ||
                 actions.GetArrayLength() == 8 &&
                 actions.EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Turning", "Punish", "Attack", "Tool", "Follow", "Stamina", "CastTurning", "TargetMemory" }) &&
				element.GetProperty("PunishComboValidated").GetBoolean() && element.GetProperty("PunishComboRequiresTarget").GetBoolean() &&
                 element.GetProperty("ValidatedAttackModes").EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Melee", "Fan" })) &&
                selected.ValueKind == JsonValueKind.Object &&
                selected.GetProperty("GlobalObject").GetString() == "F3miMmd6RE4" &&
                selected.GetProperty("Kind").GetString() == "dxFYxym9RQk" &&
                selected.GetProperty("Index").GetString() == "okyYx7CwjXs";
            if (trial && gameHash == "8A163FC3D8FA13CCB3AA1FBABD9D1EBA1C829FBAE4ED14CC05AC688CAD328D50" && !targetTrial)
                throw new InvalidOperationException("Current build trial restricted to exact target input");
            if (trial && gameHash == "349E3190B1D5CB27E10E8CB88AD2402857567989BB069115B80B264060DAB525" &&
                (commonHash != "637E4DB9D08CA4C9285B80E36088C15AEF0D2547FA92D11F48980C2B821C3102" ||
                 !((element.GetProperty("Id").GetString() == "LOCAL TRIAL Steam Raizen Turning Stamina 2026-11-26" &&
                    actions.EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Turning", "Stamina" }) ||
                    element.GetProperty("Id").GetString() == "LOCAL TRIAL Steam Raizen TargetMemory 2026-11-26" &&
                    actions.EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "TargetMemory" })) &&
                   element.GetProperty("ValidatedAttackModes").GetArrayLength() == 0 &&
                   !element.GetProperty("PunishComboValidated").GetBoolean() ||
                   element.GetProperty("Id").GetString() == "LOCAL TRIAL Steam Integrated Raizen 2026-11-26" &&
                   actions.EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Turning", "Punish", "Attack", "Tool", "Follow", "Stamina", "CastTurning", "TargetMemory" }) &&
                   element.GetProperty("ValidatedAttackModes").EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Melee", "Fan" }) &&
                   element.GetProperty("PunishComboValidated").GetBoolean() && element.GetProperty("PunishComboRequiresTarget").GetBoolean()) ||
                 selected.ValueKind != JsonValueKind.Object ||
                 selected.GetProperty("GlobalObject").GetString() != "YPDrG8hKA8g" ||
                 selected.GetProperty("Kind").GetString() != "iI1YjePn4ca" ||
                 selected.GetProperty("Index").GetString() != "Al8Yj3jCFMN"))
                throw new InvalidOperationException("Steam local trial restricted to exact signed schema and input list");
            var currentSteamTrial = trial && gameHash == "57668CBF395C8A503ABA85C8D7181D5712701F7C88ADF5B6EA49EF54DCEEEC89" &&
                commonHash == "4DB42166C9D1919083E5B03757B9E8D166145E9C39A410AC22415F1D71171DEB" &&
                element.GetProperty("Id").GetString() == "LOCAL TRIAL Steam Raizen 57668CBF 2026-11-26" &&
                actions.EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Turning", "Stamina", "TargetMemory" }) &&
                element.GetProperty("ValidatedAttackModes").GetArrayLength() == 0 &&
                !element.GetProperty("PunishComboValidated").GetBoolean() &&
                selected.ValueKind == JsonValueKind.Object && selected.GetProperty("PlayerKind").GetInt32() == 1 &&
                selected.GetProperty("GlobalObject").GetString() == "Ku0ZF1aWYsJ" &&
                selected.GetProperty("Kind").GetString() == "nJ5VIOJ8p8E" &&
                selected.GetProperty("Index").GetString() == "mpsVI6aspnF";
            if (trial && gameHash == "57668CBF395C8A503ABA85C8D7181D5712701F7C88ADF5B6EA49EF54DCEEEC89" && !currentSteamTrial)
                throw new InvalidOperationException("Current Steam trial restricted to observed target schema and core inputs");
            var newSteamTrial = trial && gameHash == "04C20C738088F6A0A15DAFA337320AEAE3124BD60E922C6521ECD154186FB716" &&
                commonHash == "38E0E8DCDBCE69283C864F105707DCA9304E668090D96B8BFD661BCAAC3FD186" &&
                element.GetProperty("Id").GetString() == "LOCAL TRIAL Steam Raizen 04C20C73 2026-11-29" &&
                actions.EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Turning", "Punish", "Attack", "Tool", "Follow", "Stamina", "CastTurning", "TargetMemory" }) &&
                element.GetProperty("ValidatedAttackModes").EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Melee", "Fan" }) &&
                element.GetProperty("PunishComboValidated").GetBoolean() && !element.GetProperty("PunishComboRequiresTarget").GetBoolean() &&
                selected.ValueKind == JsonValueKind.Object && selected.GetProperty("PlayerKind").GetInt32() == 1 &&
                selected.GetProperty("GlobalObject").GetString() == "cJu1q9SNnGA" &&
                selected.GetProperty("Kind").GetString() == "uKbfB8cNZT6" && selected.GetProperty("Index").GetString() == "YHGfBBQwQjk";
            if (trial && gameHash == "04C20C738088F6A0A15DAFA337320AEAE3124BD60E922C6521ECD154186FB716" && !newSteamTrial)
                throw new InvalidOperationException("New Steam trial restricted to exact build, target schema and integrated input list");
            var newSteamOfficial = !trial && element.GetProperty("ActuationValidated").GetBoolean() &&
                gameHash == "04C20C738088F6A0A15DAFA337320AEAE3124BD60E922C6521ECD154186FB716" &&
                commonHash == "38E0E8DCDBCE69283C864F105707DCA9304E668090D96B8BFD661BCAAC3FD186" &&
                element.GetProperty("Id").GetString() == "Nin Online Steam 04C20C73 (validated integrated)" &&
                actions.EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Turning", "Punish", "Attack", "Tool", "Follow", "Stamina", "CastTurning", "TargetMemory" }) &&
                element.GetProperty("ValidatedAttackModes").EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Melee", "Fan" }) &&
                element.GetProperty("PunishComboValidated").GetBoolean() && !element.GetProperty("PunishComboRequiresTarget").GetBoolean() &&
                selected.ValueKind == JsonValueKind.Object && selected.GetProperty("PlayerKind").GetInt32() == 1 &&
                selected.GetProperty("GlobalObject").GetString() == "cJu1q9SNnGA" &&
                selected.GetProperty("Kind").GetString() == "uKbfB8cNZT6" && selected.GetProperty("Index").GetString() == "YHGfBBQwQjk" &&
                element.GetProperty("SelectedIndex").ValueKind == JsonValueKind.Null &&
                element.GetProperty("Facing").GetString() == "viZfxkH964g" && element.GetProperty("Village").GetString() == "wI7fWJvqxcM";
            if (!trial && gameHash == "04C20C738088F6A0A15DAFA337320AEAE3124BD60E922C6521ECD154186FB716" && !newSteamOfficial)
                throw new InvalidOperationException("New Steam official profile must match the exact integrated schema");
            var currentSteamOfficial = !trial && element.GetProperty("ActuationValidated").GetBoolean() &&
                gameHash == "57668CBF395C8A503ABA85C8D7181D5712701F7C88ADF5B6EA49EF54DCEEEC89" &&
                commonHash == "4DB42166C9D1919083E5B03757B9E8D166145E9C39A410AC22415F1D71171DEB" &&
                element.GetProperty("Id").GetString() == "Nin Online Steam 57668CBF (validated core; restricted)" &&
                actions.EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Turning", "Stamina", "TargetMemory" }) &&
                element.GetProperty("ValidatedAttackModes").GetArrayLength() == 0 &&
                !element.GetProperty("PunishComboValidated").GetBoolean() &&
                selected.ValueKind == JsonValueKind.Object && selected.GetProperty("PlayerKind").GetInt32() == 1 &&
                selected.GetProperty("GlobalObject").GetString() == "Ku0ZF1aWYsJ" &&
                selected.GetProperty("Kind").GetString() == "nJ5VIOJ8p8E" &&
                selected.GetProperty("Index").GetString() == "mpsVI6aspnF";
            if (!trial && element.GetProperty("ActuationValidated").GetBoolean() &&
                gameHash == "57668CBF395C8A503ABA85C8D7181D5712701F7C88ADF5B6EA49EF54DCEEEC89" && !currentSteamOfficial)
                throw new InvalidOperationException("Current Steam official profile must be restricted to validated core and exact target schema");
            var steamOfficial = !trial && element.GetProperty("ActuationValidated").GetBoolean() &&
                gameHash == "349E3190B1D5CB27E10E8CB88AD2402857567989BB069115B80B264060DAB525" &&
                commonHash == "637E4DB9D08CA4C9285B80E36088C15AEF0D2547FA92D11F48980C2B821C3102" &&
                element.GetProperty("Id").GetString() == "Nin Online Steam 2026-11-26 (validated core; restricted)" &&
                actions.EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "Turning", "Stamina", "TargetMemory" }) &&
                element.GetProperty("ValidatedAttackModes").GetArrayLength() == 0 &&
                !element.GetProperty("PunishComboValidated").GetBoolean() &&
                selected.ValueKind == JsonValueKind.Object && selected.GetProperty("PlayerKind").GetInt32() == 1 &&
                selected.GetProperty("GlobalObject").GetString() == "YPDrG8hKA8g" &&
                selected.GetProperty("Kind").GetString() == "iI1YjePn4ca" &&
                selected.GetProperty("Index").GetString() == "Al8Yj3jCFMN";
            if (!trial && element.GetProperty("ActuationValidated").GetBoolean() &&
                gameHash == "349E3190B1D5CB27E10E8CB88AD2402857567989BB069115B80B264060DAB525" && !steamOfficial)
                throw new InvalidOperationException("Steam official profile must be restricted to validated core and exact target schema");
            if (actions.EnumerateArray().Any(a => a.GetString() == "TargetMemory") &&
                (gameHash != "5F1A25276A4FF5AC42C58E55B491191ECD0240F1C8202190A57E199CA4F59634" && !targetTrial && !steamOfficial && !currentSteamTrial && !currentSteamOfficial && !newSteamTrial && !newSteamOfficial &&
                 !(trial && gameHash == "349E3190B1D5CB27E10E8CB88AD2402857567989BB069115B80B264060DAB525" &&
                   element.GetProperty("Id").GetString() is "LOCAL TRIAL Steam Raizen TargetMemory 2026-11-26" or "LOCAL TRIAL Steam Integrated Raizen 2026-11-26") ||
                 selected.ValueKind != JsonValueKind.Object || selected.GetProperty("PlayerKind").GetInt32() != 1))
                throw new InvalidOperationException("TargetMemory requires validated build and player schema");
            if (!element.GetProperty("ActuationValidated").GetBoolean() && !trial && actions.GetArrayLength() != 0)
                throw new InvalidOperationException("Read-only profile cannot approve input");
            var modes = element.TryGetProperty("ValidatedAttackModes", out var modeList) ? modeList : default;
            if (modes.ValueKind != JsonValueKind.Undefined && (modes.ValueKind != JsonValueKind.Array ||
                modes.GetArrayLength() > 3 || modes.EnumerateArray().Any(m => m.ValueKind != JsonValueKind.String ||
                    m.GetString() is not ("Melee" or "Fan")) ||
                modes.EnumerateArray().Select(m => m.GetString()).Distinct().Count() != modes.GetArrayLength()))
                throw new InvalidOperationException("Invalid approved attack modes");
            if (modes.ValueKind == JsonValueKind.Array && modes.GetArrayLength() > 0 &&
                 (!element.GetProperty("ActuationValidated").GetBoolean() && !trial ||
                 !actions.EnumerateArray().Any(a => a.GetString() == "Attack")))
                throw new InvalidOperationException("Attack mode requires explicit Attack approval");
            // No inherited obfuscated defaults: all names are explicitly present in the signed payload.
            match = (element.Deserialize<GameMemoryProfile>() ?? throw new InvalidOperationException("Invalid signed profile"))
                with { ExternalProfile = true };
        }
        return match;
    }

    public static GameMemoryProfile? Fetch(string gameHash, string commonHash)
    {
        // A packaged, signed baseline works before its first remote publication or during an outage.
        // It cannot add executable logic and is checked with the same embedded public key.
        var local = Path.Combine(AppContext.BaseDirectory, "compatibility", "profiles.json");
        if (File.Exists(local))
        {
            var bytes = File.ReadAllBytes(local);
            var signatureBytes = Convert.FromBase64String(File.ReadAllText(local + ".sig").Trim());
            var bundled = VerifyAndSelect(bytes, signatureBytes, PublicKey, gameHash, commonHash);
            if (bundled is not null) return bundled;
        }
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(5) };
        var payload = GetLimited(client, FeedUrl);
        var signatureText = GetLimited(client, FeedUrl + ".sig");
        return VerifyAndSelect(payload, Convert.FromBase64String(System.Text.Encoding.ASCII.GetString(signatureText).Trim()),
            PublicKey, gameHash, commonHash);
    }

    private static byte[] GetLimited(HttpClient client, string url)
    {
        using var response = client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > 65536)
            throw new InvalidOperationException("Signed compatibility feed unavailable");
        using var stream = response.Content.ReadAsStream();
        using var limited = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = stream.Read(buffer)) > 0)
        {
            if (limited.Length + count > 65536) throw new InvalidOperationException("Compatibility feed too large");
            limited.Write(buffer, 0, count);
        }
        return limited.ToArray();
    }

    private static void RequireField(JsonElement element, string name)
    {
        var value = element.GetProperty(name).GetString();
        if (value is null || !FieldName.IsMatch(value)) throw new InvalidOperationException($"Invalid field {name}");
    }

    private static bool IsHash(string? hash) => hash is { Length: 64 } && hash.All(Uri.IsHexDigit);
}
