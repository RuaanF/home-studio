using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.JSInterop;
using HomeStudio.Client;
using HomeStudio.Client.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

var apiBaseUrl = builder.Configuration["ApiBaseUrl"];
builder.Services.AddScoped(sp => new HttpClient(new AuthTokenHandler(sp.GetRequiredService<IJSRuntime>()))
{
    BaseAddress = new Uri(apiBaseUrl!)
});
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<BoardState>();

await builder.Build().RunAsync();
