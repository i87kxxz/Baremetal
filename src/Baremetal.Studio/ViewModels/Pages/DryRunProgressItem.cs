using Baremetal.Shared.Models.Events;
using Baremetal.Shared.Secrets;

namespace Baremetal.Studio.ViewModels.Pages;

/// <summary>One progress row for the DryRun WhatIf event list.</summary>
public sealed class DryRunProgressItem
{
    public required string Event { get; init; }

    public string? Stage { get; init; }

    public double? Percent { get; init; }

    public string? Message { get; init; }

    public string DisplayText
    {
        get
        {
            var pct = Percent is null ? "" : $" [{Percent:0}%]";
            var stage = string.IsNullOrWhiteSpace(Stage) ? "" : $" ({Stage})";
            var message = string.IsNullOrWhiteSpace(Message) ? "" : $" — {Message}";
            return $"{Event}{stage}{pct}{message}";
        }
    }

    public static DryRunProgressItem FromEvent(ProvisionEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return new DryRunProgressItem
        {
            Event = evt.Event ?? string.Empty,
            Stage = evt.Stage,
            Percent = evt.Percent,
            Message = string.IsNullOrEmpty(evt.Message) ? evt.Message : SecretRedaction.Redact(evt.Message),
        };
    }
}
