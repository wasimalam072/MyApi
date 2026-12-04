using MyApi.Application.Features.Auth;
using MyApi.Domain.Entities;

namespace MyApi.Tests;

public sealed class LayerDependencyTests
{
    [Fact]
    public void Domain_has_no_application_or_framework_dependencies()
    {
        var references = typeof(User).Assembly.GetReferencedAssemblies().Select(reference => reference.Name!);
        Assert.DoesNotContain(references, name => name.StartsWith("MyApi.", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.", StringComparison.Ordinal));
    }

    [Fact]
    public void Application_depends_only_on_the_domain_and_framework_neutral_libraries()
    {
        var references = typeof(AuthService).Assembly.GetReferencedAssemblies().Select(reference => reference.Name!).ToArray();
        Assert.Equal(["MyApi.Domain"], references.Where(name => name.StartsWith("MyApi.", StringComparison.Ordinal)));
        Assert.DoesNotContain(references, name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
    }
}
