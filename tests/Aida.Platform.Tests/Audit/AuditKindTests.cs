using Aida.Platform.Audit;
using Xunit;

namespace Aida.Platform.Tests.Audit;

public sealed class AuditKindTests
{
    [Fact]
    public void Las_veinte_de_la_plataforma_con_su_nombre()
    {
        Assert.Equal(20, AuditKind.Platform.Count);
        Assert.Equal("session_opened", AuditKind.SessionOpened.Name);
        Assert.Equal("session_closed", AuditKind.SessionClosed.Name);
        Assert.Equal("locked", AuditKind.Locked.Name);
        Assert.Equal("unlocked", AuditKind.Unlocked.Name);
        Assert.Equal("user_created", AuditKind.UserCreated.Name);
        Assert.Equal("user_disabled", AuditKind.UserDisabled.Name);
        Assert.Equal("password_reset", AuditKind.PasswordReset.Name);
        Assert.Equal("password_changed", AuditKind.PasswordChanged.Name);
        Assert.Equal("access_recovered", AuditKind.AccessRecovered.Name);
        Assert.Equal("access_recovery_failed", AuditKind.AccessRecoveryFailed.Name);
        Assert.Equal("access_recovery_seen", AuditKind.AccessRecoverySeen.Name);
        Assert.Equal("snapshot_created", AuditKind.SnapshotCreated.Name);
        Assert.Equal("snapshot_restored", AuditKind.SnapshotRestored.Name);
        Assert.Equal("records_listed", AuditKind.RecordsListed.Name);
        Assert.Equal("record_viewed", AuditKind.RecordViewed.Name);
        Assert.Equal("user_registration_changed", AuditKind.UserRegistrationChanged.Name);
        Assert.Equal("auto_snapshot_configured", AuditKind.AutoSnapshotConfigured.Name);
        Assert.Equal("auto_snapshot_phrase_set", AuditKind.AutoSnapshotPhraseSet.Name);
        Assert.Equal("auto_snapshot_created", AuditKind.AutoSnapshotCreated.Name);
        Assert.Equal("auto_snapshot_failed", AuditKind.AutoSnapshotFailed.Name);

        Assert.Contains(AuditKind.SessionOpened, AuditKind.Platform);
        Assert.Contains(AuditKind.SessionClosed, AuditKind.Platform);
        Assert.Contains(AuditKind.Locked, AuditKind.Platform);
        Assert.Contains(AuditKind.Unlocked, AuditKind.Platform);
        Assert.Contains(AuditKind.UserCreated, AuditKind.Platform);
        Assert.Contains(AuditKind.UserDisabled, AuditKind.Platform);
        Assert.Contains(AuditKind.PasswordReset, AuditKind.Platform);
        Assert.Contains(AuditKind.PasswordChanged, AuditKind.Platform);
        Assert.Contains(AuditKind.AccessRecovered, AuditKind.Platform);
        Assert.Contains(AuditKind.AccessRecoveryFailed, AuditKind.Platform);
        Assert.Contains(AuditKind.AccessRecoverySeen, AuditKind.Platform);
        Assert.Contains(AuditKind.SnapshotCreated, AuditKind.Platform);
        Assert.Contains(AuditKind.SnapshotRestored, AuditKind.Platform);
        Assert.Contains(AuditKind.RecordsListed, AuditKind.Platform);
        Assert.Contains(AuditKind.RecordViewed, AuditKind.Platform);
        Assert.Contains(AuditKind.UserRegistrationChanged, AuditKind.Platform);
        Assert.Contains(AuditKind.AutoSnapshotConfigured, AuditKind.Platform);
        Assert.Contains(AuditKind.AutoSnapshotPhraseSet, AuditKind.Platform);
        Assert.Contains(AuditKind.AutoSnapshotCreated, AuditKind.Platform);
        Assert.Contains(AuditKind.AutoSnapshotFailed, AuditKind.Platform);
        Assert.Equal(AuditKind.AutoSnapshotFailed, AuditKind.Platform[^1]);
    }

    [Theory]
    [InlineData("agenda_changed", true)]
    [InlineData("custom_action", true)]
    [InlineData("single", true)]
    [InlineData("", false)]
    [InlineData("1invalid", false)]
    [InlineData("Invalid_Upper", false)]
    [InlineData("with-dash", false)]
    public void Declare_valida_el_nombre(string name, bool valid)
    {
        if (valid)
        {
            var kind = AuditKind.Declare(name);
            Assert.Equal(name, kind.Name);
            Assert.Equal(name, kind.ToString());
        }
        else
        {
            Assert.Throws<ArgumentException>(() => AuditKind.Declare(name));
        }
    }

    [Fact]
    public void Igualdad_por_nombre()
    {
        var k1 = AuditKind.Declare("test_event");
        var k2 = AuditKind.Declare("test_event");
        var k3 = AuditKind.Declare("other_event");

        Assert.Equal(k1, k2);
        Assert.Equal(k1.GetHashCode(), k2.GetHashCode());
        Assert.NotEqual(k1, k3);
    }
}
