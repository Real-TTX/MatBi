using System.Globalization;
using System.Reflection;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Workspaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBi.Web.Infrastructure;

/// <summary>Who may open a page. Every page carries exactly one of these. A page without one stays closed for everybody, and <c>PageTests</c> finds it.</summary>
[AttributeUsage(AttributeTargets.Class)]
public abstract class AccessAttribute : Attribute;

/// <summary>Everybody, signed in or not: sign-in, invitations, errors.</summary>
public sealed class OpenToAllAttribute : AccessAttribute;

/// <summary>Whoever has given the password and not yet the code.</summary>
public sealed class HalfSignedInAttribute : AccessAttribute;

/// <summary>Everybody who is signed in.</summary>
public sealed class SignedInAttribute : AccessAttribute;

/// <summary>Whoever has this right in the app.</summary>
public sealed class NeedsAttribute(Right right) : AccessAttribute
{
    public Right Right { get; } = right;
}

/// <summary>Whoever may do this in the workspace of the address (<c>/w/{workspace}</c>).</summary>
public sealed class NeedsLevelAttribute(WorkspaceLevel level) : AccessAttribute
{
    public WorkspaceLevel Level { get; } = level;
}

/// <summary>Whoever may do this with the dashboard of the address (<c>/w/{workspace}/dashboards/{line}</c>), with or without the rest of the workspace.</summary>
public sealed class NeedsDashboardAttribute(WorkspaceLevel level) : AccessAttribute
{
    public WorkspaceLevel Level { get; } = level;
}

/// <summary>Whoever has a link that holds (<c>/s/{token}</c>), signed in or not.</summary>
/// <param name="locked">Whether the page also opens before the password, to ask for it.</param>
public sealed class NeedsLinkAttribute(bool locked = false) : AccessAttribute
{
    public bool Locked { get; } = locked;
}

/// <summary>Checks the attribute before anything of the page runs, and opens the workspace, the dashboard or the link of the address. The services check once more.</summary>
public sealed class AccessFilter(Visitor visitor, WorkspaceService workspaces, DashboardService dashboards, LinkService links) : IAsyncAuthorizationFilter, IExceptionFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.ActionDescriptor is not CompiledPageActionDescriptor page)
        {
            return;
        }

        var access = page.ModelTypeInfo?.GetCustomAttribute<AccessAttribute>() ?? throw new InvalidOperationException($"The page {page.ViewEnginePath} does not say who may open it.");
        if (access is OpenToAllAttribute)
        {
            return;
        }

        if (access is NeedsLinkAttribute link)
        {
            var http = context.HttpContext;
            var token = context.RouteData.Values["token"] as string;
            visitor.Link = await links.VisitAsync(token, LinkCookie.Read(http.Request, token), link.Locked && HttpMethods.IsGet(http.Request.Method), http.RequestAborted);
            SecurityHeaders.ForLink(http.Response.Headers, visitor.Link?.Sites ?? []);
            context.Result = visitor.Link is null ? new StatusCodeResult(StatusCodes.Status404NotFound) : visitor.Link.Content is null && !link.Locked ? new StatusCodeResult(StatusCodes.Status403Forbidden) : null;
            return;
        }

        if (visitor.Session is not { } session)
        {
            context.Result = Go(context, "/login");
            return;
        }

        if (access is HalfSignedInAttribute)
        {
            context.Result = session.NeedsCode ? null : new LocalRedirectResult("/");
            return;
        }

        if (session.NeedsCode)
        {
            context.Result = Go(context, "/login/code");
            return;
        }

        if (access is NeedsAttribute needs && !session.Person.Can(needs.Right))
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
        }
        else if (access is NeedsLevelAttribute or NeedsDashboardAttribute)
        {
            try
            {
                if (access is NeedsLevelAttribute level)
                {
                    visitor.Workspace = await workspaces.OpenAsync(session.Person, Number("workspace"), level.Level, context.HttpContext.RequestAborted);
                }
                else
                {
                    visitor.Dashboard = await dashboards.OpenAsync(session.Person, Number("workspace"), Number("line"), ((NeedsDashboardAttribute)access).Level, context.HttpContext.RequestAborted);
                    visitor.Workspace = visitor.Dashboard.Place;
                }
            }
            catch (Exception ex) when (Answer(ex) is { } answer)
            {
                context.Result = answer;
            }
        }

        long Number(string part) => long.TryParse(context.RouteData.Values[part] as string, NumberStyles.None, CultureInfo.InvariantCulture, out var known) ? known : 0;
    }

    public void OnException(ExceptionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Result = Answer(context.Exception) ?? context.Result;
    }

    private static StatusCodeResult? Answer(Exception ex) => ex switch
    {
        NotFoundException => new StatusCodeResult(StatusCodes.Status404NotFound),
        ForbiddenException => new StatusCodeResult(StatusCodes.Status403Forbidden),
        _ => null,
    };

    private static LocalRedirectResult Go(AuthorizationFilterContext context, string page)
    {
        var request = context.HttpContext.Request;
        var from = request.Path + request.QueryString.ToString();
        return new LocalRedirectResult(HttpMethods.IsGet(request.Method) && from != "/" ? $"{page}?returnUrl={Uri.EscapeDataString(from)}" : page);
    }
}
