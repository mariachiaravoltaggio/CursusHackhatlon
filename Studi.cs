using System.Text.Json;

namespace CursusVerify;

public record Malattia(string Chiave, string Nome, string Inglese);
public record Centro(string Citta, string Struttura, double? Lat = null, double? Lon = null, string? Provincia = null);
public record Studio(
    string Nct, string TitoloOriginale, bool ConTrattamento, string? Fase,
    string? EtaMinima, string? EtaMassima, string Sesso, List<Centro> Centri, string Url);
public record RicercaStudi(string Malattia, string Fonte, DateTime Aggiornato, List<Studio> Studi);
public record Paziente(string Chiave, string Nome, int Eta, string Sesso, string Regione, List<string> Malattie, List<string> Cartella);
public record RichiestaConfronto(string? Paziente);
public record RequisitoAi(string Requisito, string? DatoInCartella);
public record ConfrontoAi(List<RequisitoAi> Requisiti);
public record RequisitoConfrontato(string Requisito, string? InCartella);
public record Confronto(List<RequisitoConfrontato> Requisiti);
public record Spiegazione(string Titolo, string CosaStudia, List<string> PerChi, string CosaComporta);

/// <summary>
/// "Cosa posso fare intanto": gli studi clinici aperti in Italia, dal registro pubblico ClinicalTrials.gov.
/// Al registro si invia solo il nome della malattia. Ogni risposta viene salvata su disco,
/// così la demo funziona anche senza rete. L'AI riscrive lo studio in parole semplici:
/// non dice mai a una persona se può partecipare, quello lo valuta il medico.
/// </summary>
public class Studi(HttpClient http, Ollama ollama, IWebHostEnvironment ambiente, ILogger<Studi> log)
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private string Cartella => Directory.CreateDirectory(Path.Combine(ambiente.ContentRootPath, "Data", "cache-studi")).FullName;

    private const string Schema = """
        {"type":"object","required":["titolo","cosaStudia","perChi","cosaComporta"],
         "properties":{"titolo":{"type":"string"},"cosaStudia":{"type":"string"},
           "perChi":{"type":"array","items":{"type":"string"}},"cosaComporta":{"type":"string"}}}
        """;

    private const string Istruzioni =
        "Riscrivi in italiano semplice la scheda di uno studio clinico, per una persona che non è medico. " +
        "Usa frasi brevi e parole comuni; spiega tra parentesi i termini medici indispensabili. " +
        "'titolo' = di cosa si occupa lo studio, in massimo 12 parole. " +
        "'cosaStudia' = due frasi: cosa vogliono capire i ricercatori e con quale trattamento o esame. " +
        "'perChi' = da 3 a 5 voci con i principali requisiti per partecipare (età, malattia, terapie in corso), una per voce. " +
        "'cosaComporta' = una o due frasi su cosa deve fare chi partecipa (visite, durata, esami), solo se il testo lo dice; altrimenti scrivi 'Lo spiega il centro al primo colloquio'. " +
        "Usa solo le informazioni del testo, senza aggiungere nulla. Non citare nomi commerciali di farmaci né nomi di aziende: usa il principio attivo o 'il farmaco in studio'. " +
        "Non dire mai al lettore che può o non può partecipare.";

    public async Task<RicercaStudi?> Cerca(Malattia malattia, CancellationToken ct)
    {
        var file = Path.Combine(Cartella, $"{malattia.Chiave}.json");
        var fonte = "registro pubblico";
        try
        {
            var url = "https://clinicaltrials.gov/api/v2/studies?pageSize=40" +
                      "&filter.overallStatus=RECRUITING&query.locn=Italy&query.cond=" + Uri.EscapeDataString(malattia.Inglese);
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(TimeSpan.FromSeconds(20));
            var json = await http.GetStringAsync(url, limite.Token);
            JsonDocument.Parse(json).Dispose();
            await File.WriteAllTextAsync(file, json, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning("Registro non raggiungibile: {Errore}", e.Message);
            if (!File.Exists(file)) return null;
            fonte = "copia salvata";
        }

        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file, ct));
        var radice = doc.RootElement;
        var studi = new List<Studio>();
        foreach (var s in radice.GetProperty("studies").EnumerateArray())
        {
            if (!s.TryGetProperty("protocolSection", out var p)) continue;
            var nct = Testo(p, "identificationModule", "nctId");
            if (nct is null) continue;

            // Solo i centri italiani che stanno ancora cercando partecipanti.
            var centri = new List<Centro>();
            if (Nodo(p, "contactsLocationsModule", "locations") is { ValueKind: JsonValueKind.Array } luoghi)
                foreach (var l in luoghi.EnumerateArray())
                    if (Stringa(l, "country") == "Italy" && Stringa(l, "status") is null or "RECRUITING")
                        centri.Add(new(Stringa(l, "city") ?? "", Stringa(l, "facility") ?? "", Numero(l, "geoPoint", "lat"), Numero(l, "geoPoint", "lon"), Stringa(l, "state")));
            if (centri.Count == 0) continue;

            var fasi = Nodo(p, "designModule", "phases") is { ValueKind: JsonValueKind.Array } f
                ? string.Join("/", f.EnumerateArray().Select(x => x.GetString()).Where(x => x is not null and not "NA").Select(x => x!.Replace("PHASE", "")))
                : "";
            studi.Add(new Studio(
                nct,
                Testo(p, "identificationModule", "briefTitle") ?? nct,
                Testo(p, "designModule", "studyType") == "INTERVENTIONAL",
                fasi.Length > 0 ? "Fase " + fasi : null,
                Eta(Testo(p, "eligibilityModule", "minimumAge")),
                Eta(Testo(p, "eligibilityModule", "maximumAge")),
                Testo(p, "eligibilityModule", "sex") switch { "FEMALE" => "Solo donne", "MALE" => "Solo uomini", _ => "Donne e uomini" },
                [.. centri.DistinctBy(c => (c.Citta, c.Struttura)).OrderBy(c => c.Citta)],
                "https://clinicaltrials.gov/study/" + nct));
        }

        return new RicercaStudi(malattia.Nome, fonte, File.GetLastWriteTime(file),
            [.. studi.OrderByDescending(s => s.ConTrattamento)]);
    }

    public async Task<Spiegazione?> Spiega(Malattia malattia, string nct, CancellationToken ct)
    {
        var pronta = Path.Combine(Cartella, $"spiega-{nct}.json");
        if (File.Exists(pronta))
        {
            await Task.Delay(ollama.AttesaRegistrate, ct);   // come per ogni risposta già pronta dell'AI
            return JsonSerializer.Deserialize<Spiegazione>(await File.ReadAllTextAsync(pronta, ct), Web);
        }

        var file = Path.Combine(Cartella, $"{malattia.Chiave}.json");
        if (!File.Exists(file)) return null;
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file, ct));
        foreach (var s in doc.RootElement.GetProperty("studies").EnumerateArray())
        {
            if (!s.TryGetProperty("protocolSection", out var p) || Testo(p, "identificationModule", "nctId") != nct) continue;

            static string Taglia(string? t, int n) => t is null ? "" : t.Length <= n ? t : t[..n] + " [...]";
            var scheda =
                $"TITLE: {Testo(p, "identificationModule", "briefTitle")}\n\n" +
                $"SUMMARY: {Taglia(Testo(p, "descriptionModule", "briefSummary"), 1800)}\n\n" +
                $"ELIGIBILITY: {Taglia(Testo(p, "eligibilityModule", "eligibilityCriteria"), 2600)}";

            var spiegazione = await ollama.ChiediJson<Spiegazione>(Istruzioni, scheda, Schema, ct, registra: false);
            if (spiegazione is not null)
                await File.WriteAllTextAsync(pronta, JsonSerializer.Serialize(spiegazione, Web), ct);
            return spiegazione;
        }
        return null;
    }

    private const string SchemaConfronto = """
        {"type":"object","required":["requisiti"],"properties":{"requisiti":{"type":"array","items":{
          "type":"object","required":["requisito","datoInCartella"],
          "properties":{"requisito":{"type":"string"},"datoInCartella":{"type":"string"}}}}}}
        """;

    private const string IstruzioniConfronto =
        "Prepari una persona al colloquio con il medico di uno studio clinico. Hai la sua cartella e i criteri dello studio. " +
        "Scegli i 6 requisiti più importanti dello studio (di inclusione e di esclusione). Per ciascuno scrivi: " +
        "'requisito' = il requisito in italiano semplice, in una riga breve; " +
        "'datoInCartella' = la riga della cartella che riguarda quel requisito, copiata ESATTAMENTE com'è scritta; " +
        "se nessuna riga della cartella lo riguarda, lascia la stringa vuota. " +
        "Non giudicare se il requisito è soddisfatto e non dire se la persona può partecipare: lo valuta il medico. " +
        "Non citare nomi commerciali di farmaci né aziende.";

    /// <summary>
    /// Accosta ogni requisito dello studio al dato della cartella che lo riguarda (cartella inventata, per la demo).
    /// Non dà giudizi: con il modello locale i "corrisponde / non corrisponde" sui criteri clinici erano a volte sbagliati.
    /// Un dato viene mostrato solo se è davvero una riga della cartella.
    /// </summary>
    public async Task<Confronto?> Confronta(Malattia malattia, string nct, Paziente paziente, CancellationToken ct)
    {
        var pronto = Path.Combine(Cartella, $"confronta-{nct}-{paziente.Chiave}.json");
        if (File.Exists(pronto))
        {
            await Task.Delay(ollama.AttesaRegistrate, ct);
            return JsonSerializer.Deserialize<Confronto>(await File.ReadAllTextAsync(pronto, ct), Web);
        }

        var file = Path.Combine(Cartella, $"{malattia.Chiave}.json");
        if (!File.Exists(file)) return null;
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file, ct));
        foreach (var s in doc.RootElement.GetProperty("studies").EnumerateArray())
        {
            if (!s.TryGetProperty("protocolSection", out var p) || Testo(p, "identificationModule", "nctId") != nct) continue;
            var criteri = Testo(p, "eligibilityModule", "eligibilityCriteria") ?? "";
            if (criteri.Length > 3200) criteri = criteri[..3200] + " [...]";

            List<string> righe =
            [
                $"Età: {paziente.Eta} anni",
                $"Sesso: {(paziente.Sesso == "F" ? "donna" : "uomo")}",
                $"Regione di residenza: {paziente.Regione}",
                .. paziente.Cartella
            ];
            var domanda = "CARTELLA\n" + string.Join("\n", righe.Select(r => "- " + r)) + $"\n\nCRITERI DELLO STUDIO\n{criteri}";
            var letto = await ollama.ChiediJson<ConfrontoAi>(IstruzioniConfronto, domanda, SchemaConfronto, ct, registra: false);
            if (letto?.Requisiti is not { Count: > 0 }) return null;

            static string Pulisci(string t) => t.Trim().Trim('-', ' ', '.', '"').ToLowerInvariant();
            var requisiti = letto.Requisiti
                .Where(r => !string.IsNullOrWhiteSpace(r.Requisito))
                .Take(7)
                .Select(r =>
                {
                    // Vale solo un dato che esiste davvero nella cartella.
                    var dato = Pulisci(r.DatoInCartella ?? "");
                    var riga = dato.Length < 6 ? null : righe.Find(x => Pulisci(x).Contains(dato) || dato.Contains(Pulisci(x)));
                    return new RequisitoConfrontato(r.Requisito.Trim(), riga);
                })
                .ToList();

            var confronto = new Confronto(requisiti);
            await File.WriteAllTextAsync(pronto, JsonSerializer.Serialize(confronto, Web), ct);
            return confronto;
        }
        return null;
    }

    /// <summary>
    /// La scheda per il medico: i dati strutturati del registro, così come sono (in inglese), senza passare dall'AI.
    /// Del promotore si mostra solo la natura (industria, università, ente pubblico), non il nome.
    /// </summary>
    public async Task<object?> PerIlMedico(Malattia malattia, string nct, CancellationToken ct)
    {
        var file = Path.Combine(Cartella, $"{malattia.Chiave}.json");
        if (!File.Exists(file)) return null;
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file, ct));
        foreach (var s in doc.RootElement.GetProperty("studies").EnumerateArray())
        {
            if (!s.TryGetProperty("protocolSection", out var p) || Testo(p, "identificationModule", "nctId") != nct) continue;

            List<object> Elenco(JsonElement? nodo, Func<JsonElement, object> crea) =>
                nodo is { ValueKind: JsonValueKind.Array } a ? [.. a.EnumerateArray().Select(crea)] : [];

            var centri = Elenco(Nodo(p, "contactsLocationsModule", "locations"), l => l)
                .Cast<JsonElement>().Where(l => Stringa(l, "country") == "Italy")
                .Select(l => new { Struttura = Stringa(l, "facility"), Citta = Stringa(l, "city"), Stato = Stringa(l, "status") })
                .OrderBy(c => c.Stato == "RECRUITING" ? 0 : 1).ThenBy(c => c.Citta).ToList();

            var codiceUe = Elenco(Nodo(p, "identificationModule", "secondaryIdInfos"), i => i).Cast<JsonElement>()
                .Where(i => (Stringa(i, "domain") ?? "").Contains("EMA") || (Stringa(i, "domain") ?? "").Contains("European", StringComparison.OrdinalIgnoreCase)
                            || (Stringa(i, "type") ?? "").Contains("EUDRACT") || (Stringa(i, "type") ?? "").Contains("CTIS"))
                .Select(i => Stringa(i, "id")).FirstOrDefault();

            return new
            {
                Nct = nct,
                TitoloUfficiale = Testo(p, "identificationModule", "officialTitle") ?? Testo(p, "identificationModule", "briefTitle"),
                CodiceUe = codiceUe,
                Tipo = Testo(p, "designModule", "studyType"),
                Fasi = Elenco(Nodo(p, "designModule", "phases"), f => f.GetString() ?? ""),
                Assegnazione = Testo(p, "designModule", "designInfo", "allocation"),
                Modello = Testo(p, "designModule", "designInfo", "interventionModel"),
                Mascheramento = Testo(p, "designModule", "designInfo", "maskingInfo", "masking"),
                Scopo = Testo(p, "designModule", "designInfo", "primaryPurpose"),
                Partecipanti = Nodo(p, "designModule", "enrollmentInfo", "count") is { ValueKind: JsonValueKind.Number } n ? n.GetInt32() : (int?)null,
                Inizio = Testo(p, "statusModule", "startDateStruct", "date"),
                FinePrevista = Testo(p, "statusModule", "primaryCompletionDateStruct", "date"),
                Aggiornato = Testo(p, "statusModule", "lastUpdatePostDateStruct", "date"),
                Promotore = Testo(p, "sponsorCollaboratorsModule", "leadSponsor", "class"),
                Bracci = Elenco(Nodo(p, "armsInterventionsModule", "armGroups"),
                    b => new { Nome = Stringa(b, "label"), Tipo = Stringa(b, "type"), Descrizione = Stringa(b, "description") }),
                EsitiPrimari = Elenco(Nodo(p, "outcomesModule", "primaryOutcomes"),
                    e => new { Misura = Stringa(e, "measure"), Quando = Stringa(e, "timeFrame") }),
                EsitiSecondari = Elenco(Nodo(p, "outcomesModule", "secondaryOutcomes"), e => Stringa(e, "measure") ?? "").Count,
                Criteri = Testo(p, "eligibilityModule", "eligibilityCriteria"),
                EtaMinima = Eta(Testo(p, "eligibilityModule", "minimumAge")),
                EtaMassima = Eta(Testo(p, "eligibilityModule", "maximumAge")),
                Centri = centri,
                Url = "https://clinicaltrials.gov/study/" + nct
            };
        }
        return null;
    }

    private static JsonElement? Nodo(JsonElement e, params string[] percorso)
    {
        foreach (var chiave in percorso)
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(chiave, out e)) return null;
        return e;
    }
    private static string? Testo(JsonElement e, params string[] percorso) =>
        Nodo(e, percorso) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static string? Stringa(JsonElement e, string chiave) => Testo(e, chiave);
    private static double? Numero(JsonElement e, params string[] percorso) =>
        Nodo(e, percorso) is { ValueKind: JsonValueKind.Number } v ? v.GetDouble() : null;
    private static string? Eta(string? eta) =>
        eta?.Replace("Years", "anni").Replace("Year", "anno").Replace("Months", "mesi").Replace("Month", "mese");
}
