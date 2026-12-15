using System.Net;
using System.Net.Http.Json;
using Microsoft.JSInterop;

namespace HomeStudio.Client.Services;

public enum AuthStatus { Checking, SignedOut, Denied, Unreachable, Failed, SignedIn }

public class AuthService(IJSRuntime js, HttpClient http)
{
    private record Me(string Username, string Email);

    public AuthStatus Status { get; private set; } = AuthStatus.Checking;
    public string? Name { get; private set; }
    public event Action? Changed;

    /// <summary>On start-up: Firebase remembers the last sign-in, so check it with the API.</summary>
    public async Task InitAsync()
    {
        Set(AuthStatus.Checking);
        string? token;
        try
        {
            // hsBoot.token waits for Firebase to load; give up rather than show "Checking" forever.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            token = await js.InvokeAsync<string?>("hsBoot.token", timeout.Token);
        }
        catch (Exception ex) when (ex is JSException or OperationCanceledException)
        {
            Console.Error.WriteLine($"Sign-in check failed: {ex.Message}");
            Set(AuthStatus.Failed);
            return;
        }

        if (token == null)
        {
            Set(AuthStatus.SignedOut);
            return;
        }
        await CheckWithApiAsync();
    }

    public async Task SignInAsync()
    {
        try
        {
            await js.InvokeAsync<string>("firebaseSignIn");
        }
        catch (JSException)
        {
            // The user closed the Google pop-up.
            Set(AuthStatus.SignedOut);
            return;
        }
        await CheckWithApiAsync();
    }

    public async Task SignOutAsync()
    {
        await js.InvokeVoidAsync("firebaseSignOut");
        Name = null;
        Set(AuthStatus.SignedOut);
    }

    // /api/auth/me checks the allow list and creates the user on first sign-in.
    private async Task CheckWithApiAsync()
    {
        try
        {
            var response = await http.GetAsync("api/auth/me");
            if (response.IsSuccessStatusCode)
            {
                var me = await response.Content.ReadFromJsonAsync<Me>();
                Name = me?.Username;
                Set(AuthStatus.SignedIn);
            }
            else
            {
                Set(response.StatusCode == HttpStatusCode.Forbidden ? AuthStatus.Denied : AuthStatus.SignedOut);
            }
        }
        catch (HttpRequestException)
        {
            Set(AuthStatus.Unreachable);
        }
    }

    private void Set(AuthStatus status)
    {
        Status = status;
        Changed?.Invoke();
    }
}
