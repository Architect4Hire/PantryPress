using Microsoft.AspNetCore.Http;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Managers.Results;
using PantryPress.Site.Hosting;

namespace PantryPress.Tests.Api;

// Every kind of facade error has one status, the same on ApiService and the public site (PP2.13): a kind added without a
// status would throw the first time a facade answered with it (PP6.2 added TooLarge and UnsupportedContent).
public sealed class ErrorKindStatusTests
{
    [Fact]
    public void Every_error_kind_has_one_status_on_both_hosts()
    {
        foreach (var kind in Enum.GetValues<ErrorKind>())
        {
            Assert.Equal(ApiProblems.StatusFor(kind), SiteProblems.StatusFor(kind));
        }

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, ApiProblems.StatusFor(ErrorKind.TooLarge));
        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, ApiProblems.StatusFor(ErrorKind.UnsupportedContent));
    }
}
