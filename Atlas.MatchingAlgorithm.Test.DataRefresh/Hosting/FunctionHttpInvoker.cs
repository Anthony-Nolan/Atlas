using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;

/// <summary>
/// Calls an HTTP function as the ASP.NET Core integration of the isolated worker does: with an <see cref="HttpRequest"/>,
/// then runs the <see cref="IActionResult"/> it returns against the response. A function that throws gets a 500, as
/// from the Functions host.
/// </summary>
internal static class FunctionHttpInvoker
{
    public static async Task<FunctionHttpResponse> Invoke(
        HttpFunction function,
        IServiceProvider scopedServices,
        string body,
        CancellationToken cancellationToken)
    {
        var context = new DefaultHttpContext { RequestServices = scopedServices, RequestAborted = cancellationToken };
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body ?? ""));
        var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        var instance = ActivatorUtilities.CreateInstance(scopedServices, function.Method.DeclaringType!);
        var arguments = function.Method.GetParameters().Select(parameter => Bind(parameter, context, function)).ToArray();

        try
        {
            var result = await FunctionMethod.Invoke(function.Method, instance, arguments);
            if (result is IActionResult actionResult)
            {
                await actionResult.ExecuteResultAsync(new ActionContext(context, new RouteData(), new ActionDescriptor()));
            }
        }
        catch (Exception exception)
        {
            return new FunctionHttpResponse(StatusCodes.Status500InternalServerError, exception.ToString());
        }

        return new FunctionHttpResponse(context.Response.StatusCode, Encoding.UTF8.GetString(responseBody.ToArray()));
    }

    private static object Bind(ParameterInfo parameter, HttpContext context, FunctionDefinition function)
    {
        if (parameter.ParameterType == typeof(HttpRequest))
        {
            return context.Request;
        }

        if (parameter.ParameterType == typeof(CancellationToken))
        {
            return context.RequestAborted;
        }

        throw new NotSupportedException($"The trigger adapter cannot bind the parameter {parameter.Name} of {function.Name}.");
    }
}

internal sealed record FunctionHttpResponse(int StatusCode, string Body);

internal static class FunctionMethod
{
    /// <summary>
    /// Invokes a function method and awaits it. Returns what it returns: the result of a <c>Task&lt;T&gt;</c>, or null for
    /// a <c>Task</c>.
    /// </summary>
    public static async Task<object> Invoke(MethodInfo method, object instance, object[] arguments)
    {
        object returned;
        try
        {
            returned = method.Invoke(instance, arguments);
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }

        if (returned is not Task task)
        {
            return returned;
        }

        await task;
        // By the declared return type: the task of an async method is a Task<VoidTaskResult> at run time, also for a Task.
        return method.ReturnType.IsGenericType
            ? task.GetType().GetProperty(nameof(Task<object>.Result))!.GetValue(task)
            : null;
    }
}
