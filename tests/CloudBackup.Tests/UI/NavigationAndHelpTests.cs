using CloudBackup.UI.ViewModels;

namespace CloudBackup.Tests.UI;

public sealed class NavigationAndHelpTests
{
    [Fact]
    public void Every_module_appears_once_in_the_sidebar()
    {
        var sections = NavigationGroup.CreateAll().SelectMany(group => group.Items).Select(item => item.Section).ToList();

        Assert.Equal(Enum.GetValues<AppSection>().OrderBy(value => value), sections.OrderBy(value => value));
        Assert.Equal(AppSection.Home, sections[0]);
    }

    [Fact]
    public void Groups_toggle_with_the_arrow()
    {
        var group = NavigationGroup.CreateAll().First(candidate => candidate.HasHeader);

        group.ToggleCommand.Execute(null);

        Assert.False(group.IsExpanded);
        Assert.False(group.ShowItems);
    }

    [Fact]
    public void Help_topics_have_steps_and_open_modules()
    {
        var help = new HelpViewModel();
        AppSection? opened = null;
        help.NavigateRequested += (_, section) => opened = section;

        Assert.All(help.Topics, topic => Assert.NotEmpty(topic.Steps));
        var drive = help.Topics.First(topic => topic.Target == AppSection.GoogleDrive);
        help.OpenCommand.Execute(drive);

        Assert.Equal(AppSection.GoogleDrive, opened);
    }

    [Fact]
    public void Help_search_filters_and_opens_matches()
    {
        var help = new HelpViewModel();

        help.Search = "restaurar";

        Assert.NotEmpty(help.Topics);
        Assert.All(help.Topics, topic => Assert.True(topic.IsExpanded));
        help.Search = "xyz-nada";
        Assert.True(help.NothingFound);
    }
}
