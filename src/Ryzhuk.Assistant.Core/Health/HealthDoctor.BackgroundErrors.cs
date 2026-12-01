using Ryzhuk.Assistant.Contracts;
using System.Globalization;

namespace Ryzhuk.Assistant.Core.Health;

public sealed partial class HealthDoctor
{
    /// <summary>
    /// STAB6: reads the counters of errors that background code swallowed on purpose. The detail is numeric only: no site id,
    /// no exception text, no path.
    /// </summary>
    private Outcome CheckBackgroundErrors()
    {
        if (_options.BackgroundErrorsProbe is not { } probe)
        {
            return new Outcome(HealthStatus.Unknown, "Rilevabile solo con l'assistente avviato.");
        }

        var (auditGaps, sendLoops) = probe();
        if (auditGaps.Count == 0 && sendLoops.Count == 0)
        {
            return new Outcome(HealthStatus.Ok, "Nessun errore in sottofondo dall'avvio.");
        }

        var last = new[] { auditGaps.LastAt, sendLoops.LastAt }.Where(t => t.HasValue).Select(t => t!.Value).DefaultIfEmpty().Max();
        var detail = string.Create(CultureInfo.InvariantCulture,
            $"Dall'avvio: {auditGaps.Count} registrazioni nel registro attività non riuscite, {sendLoops.Count} errori nell'invio a Ryzhuk OS.");
        if (last != default)
        {
            var local = TimeZoneInfo.ConvertTime(last, _options.Clock.LocalTimeZone);
            detail += string.Create(CultureInfo.InvariantCulture, $" Ultimo alle {local:HH:mm}.");
        }

        return new Outcome(HealthStatus.Warn, detail,
            "Apri la sezione Salute e, se il numero cresce, riavvia l'assistente; se continua, chiedi aiuto");
    }
}
