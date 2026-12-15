using GeminiDemo;
using GeminiDemo.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// The key is entered in the page. The session builds the Gemini services from it.
builder.Services.AddSingleton<DemoSession>();
builder.Services.AddSingleton<CallService>();
builder.Services.AddSingleton<TelemetryStore>();

await builder.Build().RunAsync();
