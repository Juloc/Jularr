using Jularr.Web.Pages;

namespace Jularr.Web.Tests;

public sealed class VideoPageTests
{
    [Fact]
    public void AnAddressKeepsItsForm()
    {
        Assert.Equal("/watch/72", VideoPage.AddressOf(72));
        Assert.Equal("/watch/72?form=b", VideoPage.AddressOf(72, VideoForm.Beside));
    }
}
