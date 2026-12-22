using Motte.Authorization;
using Xunit;

namespace Motte.Core.Tests;

public sealed class MotteAuthorizationAbstractionsTests
{
    [Fact]
    public void ResourceAccessDecision_RequiresReasonForDenials()
    {
        Assert.Equal(ResourceAccessDecisionKind.Undecided, ResourceAccessDecision.Undecided.Kind);
        Assert.True(ResourceAccessDecision.Allow().Kind == ResourceAccessDecisionKind.Allowed);
        Assert.Throws<ArgumentNullException>(() => ResourceAccessDecision.Deny(null!));
        Assert.Equal("not the owner", ResourceAccessDecision.Deny("not the owner").Reason);
    }

    [Fact]
    public void ForbiddenException_CarriesCodeAndPermission()
    {
        var exception = new MotteForbiddenException("Authz.PermissionDenied", "Not allowed", "Orders.Refund");

        Assert.Equal("Authz.PermissionDenied", exception.Code);
        Assert.Equal("Orders.Refund", exception.PermissionName);
        Assert.Throws<ArgumentException>(() => new MotteForbiddenException("", "message"));
    }
}
