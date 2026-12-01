using System.Net;
using System.Text.RegularExpressions;

namespace CursusVerify;

/// <summary>Una riga dell'avviso AIFA: una determina e il medicinale a cui si riferisce.</summary>
public record VoceAvviso(string Determina, string Oggetto, string Medicinale, string Testo);
/// <summary>Un avviso AIFA in un numero della Gazzetta (può elencare molte determine).</summary>
public record AvvisoGazzetta(int Numero, DateOnly Data, string Codice, List<VoceAvviso> Voci);
/// <summary>Un avviso che riguarda una delle cure in percorso.</summary>
public record AvvisoTrovato(string Cura, string NomeCommerciale, int NumeroGazzetta, DateOnly DataGazzetta, DateOnly ValidoDal,
    string Determina, string Oggetto, string Url);
public record ControlloGazzetta(DateTime ControllatoIl, int NumeriLetti, DateOnly? Dal, DateOnly? Al, List<AvvisoTrovato> Trovati, string? Errore);

/// <summary>
/// Dal 2025 le determine di rimborso non escono più per esteso in Gazzetta: esce un avviso AIFA che elenca
/// le determine pubblicate sul portale "TrovaNormeFarmaco", con il nome commerciale del medicinale.
/// Questa classe legge i numeri della Serie Generale degli ultimi 30 giorni, trova gli avvisi AIFA
/// e cerca il nome commerciale delle cure in percorso. La determina non la scarica: la allega la Regione.
///
/// La Gazzetta non ha un'API: si leggono le sue pagine pubbliche (elenco degli ultimi 30 giorni,
/// sommario di ogni numero, testo dell'atto). Se il sito cambia struttura il controllo non trova nulla,
/// e resta l'allegato a mano. Ogni numero letto resta in memoria fino al riavvio: un numero pubblicato non cambia.
/// </summary>
public partial class Gazzetta(HttpClient http, ILogger<Gazzetta> log)
{
    // Numeri già letti, in memoria: un numero pubblicato non cambia. Si svuota a ogni riavvio dell'app.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(DateOnly, int), List<AvvisoGazzetta>> Letti = new();
    private static readonly SemaphoreSlim UnoAllaVolta = new(1, 1);
    private static (DateTime Quando, ControlloGazzetta Esito, string Cure)? Ultimo;
    private static readonly TimeSpan Validita = TimeSpan.FromHours(1);

    /// <param name="cure">Chiave della cura e nome commerciale da cercare nell'avviso.</param>
    /// <param name="forza">true = rilegge l'elenco dei numeri anche se l'ultimo controllo è recente.</param>
    public async Task<ControlloGazzetta> Controlla(IReadOnlyList<(string Chiave, string Nome)> cure, bool forza, CancellationToken ct)
    {
        var firma = string.Join("|", cure.Select(c => c.Chiave + "=" + c.Nome));
        await UnoAllaVolta.WaitAsync(ct);
        try
        {
            if (!forza && Ultimo is { } u && u.Cure == firma && DateTime.Now - u.Quando < Validita) return u.Esito;

            var avvisi = new List<AvvisoGazzetta>();
            var numeri = new List<(DateOnly Data, int Numero)>();
            string? errore = null;
            try
            {
                numeri = await UltimiNumeri(ct);
                foreach (var (data, numero) in numeri)
                    avvisi.AddRange(await AvvisiDel(data, numero, ct));
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                log.LogWarning("Gazzetta Ufficiale non raggiungibile: {Errore}", e.Message);
                errore = "Non riesco a raggiungere il sito della Gazzetta Ufficiale. Riprova più tardi, oppure allega la determina a mano.";
            }

            var trovati = new List<AvvisoTrovato>();
            foreach (var (chiave, nome) in cure)
            {
                var parola = new Regex(@"\b" + Regex.Escape(nome) + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                foreach (var a in avvisi.OrderBy(a => a.Data))
                    foreach (var v in a.Voci.Where(v => parola.IsMatch(v.Medicinale) || parola.IsMatch(v.Testo)))
                        trovati.Add(new AvvisoTrovato(chiave, nome, a.Numero, a.Data, a.Data.AddDays(1), v.Determina, v.Oggetto,
                            $"https://www.gazzettaufficiale.it/atto/serie_generale/caricaDettaglioAtto/originario?atto.dataPubblicazioneGazzetta={a.Data:yyyy-MM-dd}&atto.codiceRedazionale={a.Codice}"));
            }

            var esito = new ControlloGazzetta(DateTime.Now, numeri.Count,
                numeri.Count > 0 ? numeri.Min(n => n.Data) : null, numeri.Count > 0 ? numeri.Max(n => n.Data) : null, trovati, errore);
            if (errore is null) Ultimo = (DateTime.Now, esito, firma);
            return esito;
        }
        finally { UnoAllaVolta.Release(); }
    }

    /// <summary>I numeri della Serie Generale degli ultimi 30 giorni, dalla pagina pubblica della Gazzetta.</summary>
    private async Task<List<(DateOnly, int)>> UltimiNumeri(CancellationToken ct)
    {
        var pagina = await Scarica("30giorni/serie_generale", ct);
        return [.. NumeroInElenco().Matches(pagina)
            .Select(m => (DateOnly.ParseExact(m.Groups[1].Value, "yyyy-MM-dd"), int.Parse(m.Groups[2].Value)))
            .Distinct().OrderBy(n => n.Item1)];
    }

    /// <summary>Gli avvisi AIFA di un numero: dalla memoria se già letto, altrimenti dal sommario e dal testo degli atti.</summary>
    private async Task<List<AvvisoGazzetta>> AvvisiDel(DateOnly data, int numero, CancellationToken ct)
    {
        if (Letti.TryGetValue((data, numero), out var giaLetti)) return giaLetti;

        var sommario = await Scarica($"gazzetta/serie_generale/caricaDettaglio?dataPubblicazioneGazzetta={data:yyyy-MM-dd}&numeroGazzetta={numero}", ct);
        var avvisi = new List<AvvisoGazzetta>();
        // Ogni atto del sommario è un blocco "risultato"; l'avviso AIFA è quello che cita TrovaNormeFarmaco.
        foreach (var blocco in sommario.Split("class=\"risultato\"").Skip(1))
        {
            if (!blocco.Contains("TrovaNormeFarmaco") || CodiceRedazionale().Match(blocco) is not { Success: true } codice) continue;
            var atto = Testo(await Scarica(
                $"atto/serie_generale/caricaArticoloDefault/originario?atto.dataPubblicazioneGazzetta={data:yyyy-MM-dd}" +
                $"&atto.codiceRedazionale={codice.Groups[1].Value}&atto.tipoProvvedimento=COMUNICATO", ct));
            var voci = Voci(atto);
            if (voci.Count > 0) avvisi.Add(new AvvisoGazzetta(numero, data, codice.Groups[1].Value, voci));   // una rettifica non ha voci
        }
        Letti[(data, numero)] = avvisi;
        return avvisi;
    }

    /// <summary>
    /// Le righe numerate dell'avviso, nella forma:
    /// "1) DET PRES 1569/2026 del 6 novembre 2026 avente ad oggetto «…» del medicinale APIXABAN SUN;"
    /// </summary>
    private static List<VoceAvviso> Voci(string atto)
    {
        var voci = new List<VoceAvviso>();
        foreach (Match m in VoceNumerata().Matches(atto))
        {
            var riga = m.Groups[1].Value.Trim().TrimEnd(';', '.', ' ');
            var determina = Determina().Match(riga) is { Success: true } d ? d.Value.Trim() : "";
            var oggetto = Oggetto().Match(riga) is { Success: true } o ? o.Groups[1].Value.Trim(' ', '"', '«', '»') : "";
            var medicinale = Medicinale().Match(riga) is { Success: true } n ? n.Groups[1].Value.Trim(' ', '"', '«', '»', ';', '.') : "";
            voci.Add(new VoceAvviso(determina, oggetto, medicinale, riga));
        }
        return voci;
    }

    private async Task<string> Scarica(string percorso, CancellationToken ct)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromSeconds(30));
        return await http.GetStringAsync(percorso, limite.Token);
    }

    /// <summary>Da HTML a testo semplice. Le virgolette « » del sito arrivano come caratteri non validi: diventano ".</summary>
    private static string Testo(string html)
    {
        var t = Script().Replace(html, " ");
        t = WebUtility.HtmlDecode(Tag().Replace(t, " ")).Replace('�', '"');
        return Spazi().Replace(t, " ").Trim();
    }

    [GeneratedRegex(@"dataPubblicazioneGazzetta=(\d{4}-\d{2}-\d{2})(?:&amp;|&)numeroGazzetta=(\d+)")] private static partial Regex NumeroInElenco();
    [GeneratedRegex(@"codiceRedazionale=(\w+)")] private static partial Regex CodiceRedazionale();
    [GeneratedRegex(@"\d+\)\s*(DET\b.*?)(?=;\s*\d+\)\s*DET\b|\.\s*L'efficacia|$)", RegexOptions.Singleline)] private static partial Regex VoceNumerata();
    // "del 6 novembre 2026", "dell'11 novembre 2026", "del 24/07/2026"
    [GeneratedRegex(@"^DET\s+PRES\.?\s*[\d/]+\s+del(?:l')?\s*(?:\d{1,2}\s+\w+\s+\d{4}|\d{2}/\d{2}/\d{4})")] private static partial Regex Determina();
    // Di solito "… del medicinale NOME"; alcune righe (piani terapeutici) citano i farmaci solo dentro l'oggetto.
    [GeneratedRegex(@"avente ad oggetto\s+(.*?)\s*(?:(?:del|relativ[oaie]\s+al)\s+medicinale\b|$)", RegexOptions.Singleline)] private static partial Regex Oggetto();
    [GeneratedRegex(@".*\bmedicinale\s+(.+)$", RegexOptions.Singleline)] private static partial Regex Medicinale();
    [GeneratedRegex(@"<script.*?</script>|<style.*?</style>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex Script();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tag();
    [GeneratedRegex(@"\s+")] private static partial Regex Spazi();
}
