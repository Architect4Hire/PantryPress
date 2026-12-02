using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace PantryPress.ApiService.Http;

/// <summary>
/// The route's body is never read as a form (PP6.2). MVC's form value providers read and parse the whole body before the
/// action runs whenever the request says it is a form - <c>multipart/form-data</c> or <c>application/x-www-form-urlencoded</c>
/// - which for a route that streams a file's own bytes is a second reading, of up to the whole upload, by a parser that was
/// never asked for. This takes them away for the route, before binding, so its body is read once, by its facade.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
internal sealed class DisableFormBindingAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var factories = context.ValueProviderFactories;
        factories.RemoveType<FormValueProviderFactory>();
        factories.RemoveType<FormFileValueProviderFactory>();
        factories.RemoveType<JQueryFormValueProviderFactory>();
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
