using AppleMusicLyrics.App;
using Xunit;

namespace AppleMusicLyrics.Tests.Updates;

public sealed class CrashExitTests
{
    [Fact]
    public void AJustInstalledVersionExitsSilentlyWhileTheHelperStillWatchesIt()
        => Assert.True(App.App.ExitsSilentlyOnCrash(false, App.App.UpdateOutcomeInstalled, TimeSpan.FromSeconds(3)));

    [Fact]
    public void AJustInstalledVersionReportsACrashAfterItsStartupCheck()
    {
        Assert.False(App.App.ExitsSilentlyOnCrash(false, App.App.UpdateOutcomeInstalled, App.App.UpdatedStartupWindow));
        Assert.False(App.App.ExitsSilentlyOnCrash(false, App.App.UpdateOutcomeInstalled, TimeSpan.FromHours(3)));
    }

    [Fact]
    public void TheStartupWindowOutlastsTheUpdateHelpersCheck()
        => Assert.True(App.App.UpdatedStartupWindow > TimeSpan.FromSeconds(4));

    [Theory]
    [InlineData(null)]
    [InlineData("failed")]
    public void AnOrdinaryOrRolledBackLaunchReportsACrash(string? outcome)
        => Assert.False(App.App.ExitsSilentlyOnCrash(false, outcome, TimeSpan.Zero));

    [Fact]
    public void AVersionAwaitingConfirmationExitsSilentlyUntilTheHelperGivesUp()
    {
        const App.App.UpdatedStartupCheck awaiting = App.App.UpdatedStartupCheck.AwaitingConfirmation;
        // Still silent after the fixed window: the helper has not committed the update yet.
        Assert.True(App.App.ExitsSilentlyOnCrash(false, App.App.UpdateOutcomeInstalled, TimeSpan.FromSeconds(20), awaiting));
        Assert.False(App.App.ExitsSilentlyOnCrash(false, App.App.UpdateOutcomeInstalled,
            Infrastructure.Windows.Updates.UpdateHandoff.StartupConfirmationTimeout, awaiting));
    }

    [Fact]
    public void AConfirmedVersionReportsACrashAtOnce()
        => Assert.False(App.App.ExitsSilentlyOnCrash(false, App.App.UpdateOutcomeInstalled, TimeSpan.FromSeconds(3),
            App.App.UpdatedStartupCheck.Confirmed));

    [Fact]
    public void ASmokeTestAlwaysExitsSilently()
        => Assert.True(App.App.ExitsSilentlyOnCrash(true, null, TimeSpan.FromHours(1)));
}
