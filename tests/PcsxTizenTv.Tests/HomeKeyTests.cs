using Xunit;

namespace PcsxTizenTv.Tests;

public class HomeKeyTests
{
    [Theory]
    [InlineData("Home")]
    [InlineData("XF86Home")]
    [InlineData("XF86HomePage")]
    [InlineData("XF86HomeScreen")]
    public void Home_is_not_confirmation(string name)
    {
        Assert.True(TvRemoteNav.IsHome(name));
        Assert.Equal(TvRemoteNav.PickerAction.None, TvRemoteNav.MapPicker(name, 0));
    }

    [Theory]
    [InlineData("Return")]
    [InlineData("XF86Back")]
    [InlineData("XF86Exit")]
    [InlineData("Menu")]
    [InlineData(null)]
    public void Other_keys_do_not_request_exit(string? name) =>
        Assert.False(TvRemoteNav.IsHome(name));
}
