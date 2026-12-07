using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using MyApi.Application.Common.Logging;

namespace MyApi.Presentation.Filters;

/// <summary>Wraps controller actions without changing their results or exception handling.</summary>
public sealed class OperationLoggingFilter(ILogger<OperationLoggingFilter> logger) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        string name = context.ActionDescriptor is ControllerActionDescriptor action
            ? $"{action.ControllerTypeInfo.Name}.{action.MethodInfo.Name}" : "ControllerAction";
        var operation = OperationLog.Start(logger, name);
        try
        {
            ActionExecutedContext executed = await next();
            if (executed.Exception is OperationCanceledException && context.HttpContext.RequestAborted.IsCancellationRequested)
                operation.Cancel();
            else if (executed.Exception is not null && !executed.ExceptionHandled)
                operation.Fail(executed.Exception);
            else
                operation.Complete((executed.Result as IStatusCodeActionResult)?.StatusCode ?? context.HttpContext.Response.StatusCode);
        }
        catch (OperationCanceledException) when (context.HttpContext.RequestAborted.IsCancellationRequested)
        {
            operation.Cancel();
            throw;
        }
        catch (Exception exception)
        {
            operation.Fail(exception);
            throw;
        }
        finally { operation.Dispose(); }
    }
}
