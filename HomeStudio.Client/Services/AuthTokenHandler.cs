using System.Net.Http.Headers;
using Microsoft.JSInterop;

namespace HomeStudio.Client.Services;

/// <summary>Adds a fresh Firebase ID token to every API call. Firebase refreshes it when it expires.</summary>
public class AuthTokenHandler(IJSRuntime js) : DelegatingHandler(new HttpClientHandler())
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await js.InvokeAsync<string?>("hsBoot.token", cancellationToken);
        if (token != null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return await base.SendAsync(request, cancellationToken);
    }
}
