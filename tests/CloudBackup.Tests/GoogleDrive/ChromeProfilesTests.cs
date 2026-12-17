using CloudBackup.Infrastructure.GoogleDrive;

namespace CloudBackup.Tests.GoogleDrive;

public sealed class ChromeProfilesTests
{
    private const string LocalState = """
        {
          "profile": {
            "info_cache": {
              "Default": { "name": "Pessoal", "user_name": "pessoal@gmail.com" },
              "Profile 2": { "name": "Trabalho", "user_name": "" }
            },
            "last_active_profiles": [ "Profile 2" ]
          }
        }
        """;

    [Fact]
    public void Reads_profiles_and_the_ones_open_last()
    {
        var (profiles, lastActive) = ChromeProfiles.Parse(LocalState);

        Assert.Equal(["Default", "Profile 2"], profiles.Select(profile => profile.Directory));
        Assert.Equal("Pessoal (pessoal@gmail.com)", profiles[0].Label);
        Assert.Equal("Trabalho", profiles[1].Label);
        Assert.Equal(["Profile 2"], lastActive);
        Assert.Empty(ChromeProfiles.Parse("{}").Profiles);
    }

    [Fact]
    public void Decides_where_the_login_opens()
    {
        var (profiles, _) = ChromeProfiles.Parse(LocalState);
        const string exe = @"C:\Chrome\chrome.exe";

        var one = ChromeProfiles.Decide(new ChromeState(exe, profiles, ["Profile 2"], true));
        Assert.Equal(BrowserDecisionKind.Profile, one.Kind);
        Assert.Equal("Profile 2", one.Profile?.Directory);

        var two = ChromeProfiles.Decide(new ChromeState(exe, profiles, ["Default", "Profile 2"], true));
        Assert.Equal(BrowserDecisionKind.Ask, two.Kind);
        Assert.Equal(2, two.Candidates.Count);

        var closed = ChromeProfiles.Decide(new ChromeState(exe, profiles, [], false));
        Assert.Equal(BrowserDecisionKind.Ask, closed.Kind);

        var single = ChromeProfiles.Decide(new ChromeState(exe, [profiles[0]], [], false));
        Assert.Equal(BrowserDecisionKind.Profile, single.Kind);

        Assert.Equal(BrowserDecisionKind.Default, ChromeProfiles.Decide(ChromeState.None).Kind);
    }
}
