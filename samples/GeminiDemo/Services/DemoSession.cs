using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Extensions.AI;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GeminiDemo.Services;

/// <summary>
/// Holds the visitor's key in memory and builds the Gemini services from it.
/// The key is never written to storage. It lives in this object only.
/// </summary>
public sealed class DemoSession
{
    /// <summary>The per-request ceiling in USD. It matches the limit the Server app used.</summary>
    public const decimal RequestBudgetUsd = 0.25m;

    /// <summary>The non-obsolete text models from <c>GeminiConstants.Models</c>.</summary>
    public static readonly (string Label, string Id)[] TextModels =
    [
        ("Gemini 3.5 Flash Lite (default, free tier)", GeminiConstants.Models.Gemini35FlashLite),
        ("Gemini 3.1 Flash Lite", GeminiConstants.Models.Gemini31FlashLite),
        ("Gemini 3.8 Flash", GeminiConstants.Models.Gemini38Flash),
        ("Gemini 3.6 Flash", GeminiConstants.Models.Gemini36Flash),
        ("Gemini 3 Flash Preview", GeminiConstants.Models.Gemini3Flash),
        ("Gemini 3.1 Pro (custom tools)", GeminiConstants.Models.Gemini31ProCustomTools),
        ("Gemini Helium", GeminiConstants.Models.GeminiHelium),
        ("Gemini 4 Hydrogen (free tier)", GeminiConstants.Models.Gemini4Hydrogen),
        ("Gemini 4 Carbon (paid)", GeminiConstants.Models.Gemini4Carbon),
        ("Gemini 4 Neon (paid)", GeminiConstants.Models.Gemini4Neon)
    ];

    private string? _key;
    private ServiceProvider? _services;

    /// <summary>Raised after the key or a setting changes.</summary>
    public event Action? Changed;

    public bool IsSet => _services is not null;

    /// <summary>Status text for the top bar and the Settings page. Never includes the key.</summary>
    public string KeyStatus => IsSet ? "key set (memory only)" : "no key";

    /// <summary>The model passed with every request.</summary>
    public string Model { get; private set; } = GeminiConstants.Models.Gemini35FlashLite;

    /// <summary>The daily limit in USD for this tab.</summary>
    public decimal DayBudgetUsd { get; private set; } = 1.00m;

    /// <summary>How long a request may take.</summary>
    public int TimeoutSeconds { get; private set; } = 180;

    /// <summary>True after a key is set. Used to enable the pages that need one.</summary>
    public bool Ready => _services is not null;

    /// <summary>
    /// Builds the services from the key and the current settings. Replaces the old container.
    /// </summary>
    public void SetKey(string? key)
    {
        var trimmed = key?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new ArgumentException("Enter a key first. The key cannot be empty.");
        }

        var previous = _services;
        _services = Build(trimmed);
        _key = trimmed;
        previous?.Dispose();
        Changed?.Invoke();
    }

    /// <summary>Drops the key and the services built from it.</summary>
    public void Clear()
    {
        var previous = _services;
        _services = null;
        _key = null;
        previous?.Dispose();
        Changed?.Invoke();
    }

    /// <summary>Changes the model. Rebuilds the container when a key is set.</summary>
    public void SetModel(string model)
    {
        if (string.Equals(Model, model, StringComparison.Ordinal))
        {
            return;
        }

        Model = model;
        Rebuild();
    }

    /// <summary>Changes the daily limit. Rebuilds the container when a key is set.</summary>
    public void SetDayBudget(decimal value)
    {
        var clamped = Math.Clamp(value, 0.10m, 100m);
        if (clamped == DayBudgetUsd)
        {
            return;
        }

        DayBudgetUsd = clamped;
        Rebuild();
    }

    /// <summary>Resolves a service from the container built for the key.</summary>
    public T Get<T>() where T : notnull
    {
        var services = _services
            ?? throw new InvalidOperationException("Paste a key in the top bar first.");

        return services.GetRequiredService<T>();
    }

    /// <summary>The governor's running total for this container, in USD.</summary>
    public decimal TodaySpendUsd
    {
        get
        {
            if (_services is null)
            {
                return 0m;
            }

            try
            {
                return _services.GetRequiredService<ICostGovernor>().GetTodaySpend();
            }
            catch
            {
                return 0m;
            }
        }
    }

    /// <summary>Replaces the key with a marker in any text the page shows.</summary>
    public string Redact(string? value)
    {
        if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(_key))
        {
            return value ?? string.Empty;
        }

        return value.Replace(_key, "[key hidden]", StringComparison.Ordinal);
    }

    private void Rebuild()
    {
        if (_key is null)
        {
            Changed?.Invoke();
            return;
        }

        var previous = _services;
        _services = Build(_key);
        previous?.Dispose();
        Changed?.Invoke();
    }

    private ServiceProvider Build(string key)
    {
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddGemini(options =>
        {
            options.ApiKey = key;
            options.DefaultModel = Model;
            options.TimeoutSeconds = TimeoutSeconds;

            // Retries off on purpose. A 429 must reach the page, and the app never retries in a loop.
            options.MaxRetries = 0;

            // The budget check adds a token-count call before each request, so allow headroom.
            options.RateLimit = new RateLimitOptions
            {
                Enabled = true,
                RequestsPerMinute = 30
            };

            options.Budget = new BudgetOptions
            {
                MaxCostPerDayUsd = DayBudgetUsd,
                MaxCostPerRequestUsd = RequestBudgetUsd
            };
        });

        services.AddGeminiChatClient(Model);

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = false,
            ValidateOnBuild = false
        });
    }
}
