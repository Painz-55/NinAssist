using System.Security.Cryptography;
using System.Text.Json;
using NinOnlineAutoAssist.Live;

namespace Modern.Tests;

public class SteamOfficialCatalogTests
{
    [Fact]
    public void NewBuildTrialRequiresExactSignedScopeAndCannotBecomeOfficialWithoutValidation()
    {
        var trial = GameMemoryProfile.Updated20261104 with
        {
            Id = "LOCAL TRIAL Steam Raizen 04C20C73 2026-11-29",
            Sha256 = "04C20C738088F6A0A15DAFA337320AEAE3124BD60E922C6521ECD154186FB716",
            CommonSha256 = "38E0E8DCDBCE69283C864F105707DCA9304E668090D96B8BFD661BCAAC3FD186",
            ExternalProfile = true, ExperimentalTrial = true, ActuationValidated = false,
            ValidatedInputKinds = ["Turning", "Punish", "Attack", "Tool", "Follow", "Stamina", "CastTurning", "TargetMemory"],
            ValidatedAttackModes = ["Melee", "Fan"], PunishComboValidated = true, PunishComboRequiresTarget = false,
            SelectedIndex = null, SelectedTarget = new("cJu1q9SNnGA", "uKbfB8cNZT6", "YHGfBBQwQjk", 1)
        };
        GameMemoryProfile? Verify(GameMemoryProfile candidate)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var payload = JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, profiles = new[] { candidate } });
            return SignedProfileCatalog.VerifyAndSelect(payload, key.SignData(payload, HashAlgorithmName.SHA256),
                key.ExportSubjectPublicKeyInfoPem(), candidate.Sha256, candidate.CommonSha256);
        }
        Assert.NotNull(Verify(trial));
        Assert.Throws<InvalidOperationException>(() => Verify(trial with { PunishComboRequiresTarget = true }));
        Assert.Throws<InvalidOperationException>(() => Verify(trial with { SelectedTarget = trial.SelectedTarget! with { Index = "wrong" } }));
        Assert.Throws<InvalidOperationException>(() => Verify(trial with { ValidatedAttackModes = ["Melee"] }));
        Assert.Throws<InvalidOperationException>(() => Verify(trial with { CommonSha256 = new string('0', 64) }));
        Assert.Throws<InvalidOperationException>(() => Verify(trial with { ExperimentalTrial = false, ActuationValidated = true, Id = "official" }));
    }

    [Fact]
    public void NewSteamPackagedProfileIsSignedExactAndTargetlessOnlyForPunish()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "compatibility", "package-profiles.json");
        var profile = SignedProfileCatalog.VerifyAndSelect(File.ReadAllBytes(path),
            Convert.FromBase64String(File.ReadAllText(path + ".sig").Trim()), SignedProfileCatalog.PublicKey,
            "04C20C738088F6A0A15DAFA337320AEAE3124BD60E922C6521ECD154186FB716",
            "38E0E8DCDBCE69283C864F105707DCA9304E668090D96B8BFD661BCAAC3FD186");
        Assert.NotNull(profile);
        Assert.Equal("Nin Online Steam 04C20C73 (validated integrated)", profile.Id);
        Assert.True(profile.ActuationValidated);
        Assert.False(profile.ExperimentalTrial);
        Assert.Equal(["Turning", "Punish", "Attack", "Tool", "Follow", "Stamina", "CastTurning", "TargetMemory"], profile.ValidatedInputKinds);
        Assert.Equal(["Melee", "Fan"], profile.ValidatedAttackModes);
        Assert.True(profile.PunishComboValidated);
        Assert.False(profile.PunishComboRequiresTarget);
        Assert.Null(profile.SelectedIndex);
        Assert.Equal("viZfxkH964g", profile.Facing);
    }

    [Fact]
    public void CurrentSteamPackagedProfileHasValidSignatureAndRestrictedCore()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "compatibility", "package-profiles.json");
        var profile = SignedProfileCatalog.VerifyAndSelect(File.ReadAllBytes(path),
            Convert.FromBase64String(File.ReadAllText(path + ".sig").Trim()), SignedProfileCatalog.PublicKey,
            "57668CBF395C8A503ABA85C8D7181D5712701F7C88ADF5B6EA49EF54DCEEEC89",
            "4DB42166C9D1919083E5B03757B9E8D166145E9C39A410AC22415F1D71171DEB");
        Assert.NotNull(profile);
        Assert.Equal("Nin Online Steam 57668CBF (validated core; restricted)", profile.Id);
        Assert.Equal(["Turning", "Stamina", "TargetMemory"], profile.ValidatedInputKinds);
        Assert.Empty(profile.ValidatedAttackModes);
        Assert.False(profile.PunishComboValidated);
        Assert.Equal("JLqVBnE8AGm", profile.Facing);
        Assert.Equal("LVaVBYIhYqD", profile.Village);
    }

    [Fact]
    public void NewSteamTrialRequiresExactBuildTargetAndRestrictedInputs()
    {
        var profile = GameMemoryProfile.Updated20261104 with
        {
            Id = "LOCAL TRIAL Steam Raizen 57668CBF 2026-11-26",
            Sha256 = "57668CBF395C8A503ABA85C8D7181D5712701F7C88ADF5B6EA49EF54DCEEEC89",
            CommonSha256 = "4DB42166C9D1919083E5B03757B9E8D166145E9C39A410AC22415F1D71171DEB",
            ExternalProfile = true, ExperimentalTrial = true, ActuationValidated = false,
            ValidatedInputKinds = ["Turning", "Stamina", "TargetMemory"],
            ValidatedAttackModes = [], PunishComboValidated = false, SelectedIndex = null,
            SelectedTarget = new("Ku0ZF1aWYsJ", "nJ5VIOJ8p8E", "mpsVI6aspnF", 1)
        };
        GameMemoryProfile? Verify(GameMemoryProfile candidate)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var payload = JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, profiles = new[] { candidate } });
            return SignedProfileCatalog.VerifyAndSelect(payload, key.SignData(payload, HashAlgorithmName.SHA256),
                key.ExportSubjectPublicKeyInfoPem(), candidate.Sha256, candidate.CommonSha256);
        }
        Assert.NotNull(Verify(profile));
        Assert.Throws<InvalidOperationException>(() => Verify(profile with { ValidatedInputKinds = ["Turning", "Stamina", "TargetMemory", "Follow"] }));
        Assert.Throws<InvalidOperationException>(() => Verify(profile with { SelectedTarget = profile.SelectedTarget! with { Index = "wrong" } }));
        Assert.Throws<InvalidOperationException>(() => Verify(profile with { CommonSha256 = new string('0', 64) }));
    }

    [Fact]
    public void PackagedSteamProfileHasValidSignatureAndRestrictedInputs()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "compatibility", "package-profiles.json");
        var profile = SignedProfileCatalog.VerifyAndSelect(File.ReadAllBytes(path),
            Convert.FromBase64String(File.ReadAllText(path + ".sig").Trim()), SignedProfileCatalog.PublicKey,
            "349E3190B1D5CB27E10E8CB88AD2402857567989BB069115B80B264060DAB525",
            "637E4DB9D08CA4C9285B80E36088C15AEF0D2547FA92D11F48980C2B821C3102");
        Assert.NotNull(profile);
        Assert.Equal("Nin Online Steam 2026-11-26 (validated core; restricted)", profile.Id);
        Assert.Equal(["Turning", "Stamina", "TargetMemory"], profile.ValidatedInputKinds);
        Assert.Empty(profile.ValidatedAttackModes);
    }

    [Fact]
    public void ExactSteamCoreProfileIsAcceptedButUnvalidatedInputsAreRejected()
    {
        var baseline = GameMemoryProfile.Updated20261104;
        var official = baseline with
        {
            Id = "Nin Online Steam 2026-11-26 (validated core; restricted)",
            Sha256 = "349E3190B1D5CB27E10E8CB88AD2402857567989BB069115B80B264060DAB525",
            CommonSha256 = "637E4DB9D08CA4C9285B80E36088C15AEF0D2547FA92D11F48980C2B821C3102",
            ExperimentalTrial = false, ActuationValidated = true,
            ValidatedInputKinds = ["Turning", "Stamina", "TargetMemory"],
            ValidatedAttackModes = [], PunishComboValidated = false,
            SelectedIndex = null,
            SelectedTarget = new("YPDrG8hKA8g", "iI1YjePn4ca", "Al8Yj3jCFMN", 1)
        };
        GameMemoryProfile? Verify(GameMemoryProfile profile)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var payload = JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, profiles = new[] { profile } });
            var signature = key.SignData(payload, HashAlgorithmName.SHA256);
            return SignedProfileCatalog.VerifyAndSelect(payload, signature, key.ExportSubjectPublicKeyInfoPem(),
                profile.Sha256, profile.CommonSha256);
        }
        Assert.NotNull(Verify(official));
        Assert.Throws<InvalidOperationException>(() => Verify(official with { ValidatedInputKinds = ["Turning", "Stamina", "TargetMemory", "Follow"] }));
        Assert.Throws<InvalidOperationException>(() => Verify(official with { ValidatedAttackModes = ["Fan"] }));
        Assert.Throws<InvalidOperationException>(() => Verify(official with { SelectedTarget = official.SelectedTarget! with { Index = "other" } }));
        Assert.Throws<InvalidOperationException>(() => Verify(official with { CommonSha256 = new string('0', 64) }));
    }
}
