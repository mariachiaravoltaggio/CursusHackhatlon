using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CursusVerify;

/// <summary>
/// Collegamento al modello AI locale (Ollama): nessun testo esce dal computer.
/// Se Ollama non risponde i metodi restituiscono null e l'app continua con le sole regole.
///
/// Risposte registrate: le risposte del modello vero per gli esempi della demo sono salvate in Data/risposte-ai/,
/// con un'impronta della domanda (istruzioni, testo, immagine, schema). Se la stessa domanda torna, si riusa la risposta
/// salvata dopo una breve attesa, così la demo funziona anche su un computer senza Ollama.
/// "Ollama:Risposte":
///   "registrate" (predefinito) riusa le risposte salvate; le domande nuove vanno al modello e NON si salvano
///                (un annuncio incollato da chi prova la demo non finisce su disco);
///   "registra"   come sopra, ma salva le risposte nuove: si usa per preparare gli esempi della demo;
///   "vere"       chiede sempre al modello e aggiorna le risposte salvate.
/// </summary>
public class Ollama(HttpClient http, IConfiguration config, IWebHostEnvironment ambiente, ILogger<Ollama> log)
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions Leggibile = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    // Lo stesso modello legge testi e immagini: ne resta in memoria uno solo.
    public string ModelloTesto => config["Ollama:ModelloTesto"] ?? "qwen3-vl:4b-instruct";
    public string ModelloImmagini => config["Ollama:ModelloImmagini"] ?? "qwen3-vl:4b-instruct";
    private string Modo => (config["Ollama:Risposte"] ?? "registrate").Trim().ToLowerInvariant();
    private bool UsaSalvate => Modo != "vere";
    private bool SalvaNuove => Modo is "registra" or "vere";
    /// <summary>Quanto si aspetta prima di dare una risposta già pronta: il tempo di vedere che l'AI sta lavorando.</summary>
    public TimeSpan AttesaRegistrate => TimeSpan.FromSeconds(double.TryParse(config["Ollama:AttesaSecondi"], out var s) ? s : 3);
    private string Cartella => Directory.CreateDirectory(Path.Combine(ambiente.ContentRootPath, "Data", "risposte-ai")).FullName;

    /// <summary>Una risposta del modello vero, salvata. "Domanda" è solo l'inizio del testo, per riconoscerla a occhio.</summary>
    private record Registrata(string Modello, DateTime Quando, string Domanda, string Risposta);

    /// <summary>
    /// Chiede al modello una risposta JSON che rispetta lo schema dato.
    /// registra = false per chi ha già un proprio archivio delle risposte (gli studi clinici, per codice NCT).
    /// </summary>
    public async Task<T?> ChiediJson<T>(string sistema, string utente, string schemaJson, CancellationToken ct, bool registra = true) where T : class
    {
        var contenuto = await Chiedi(ModelloTesto, sistema, utente, null, JsonNode.Parse(schemaJson), registra, ct);
        if (contenuto is null) return null;
        try { return JsonSerializer.Deserialize<T>(contenuto, Web); }
        catch (JsonException e) { log.LogWarning(e, "Risposta AI non leggibile"); return null; }
    }

    /// <summary>Trascrive il testo visibile in un'immagine (screenshot di un annuncio).</summary>
    public Task<string?> LeggiImmagine(string immagineBase64, CancellationToken ct) =>
        Chiedi(ModelloImmagini,
            "Trascrivi fedelmente tutto il testo visibile nell'immagine, in ordine di lettura. " +
            "Scrivi solo il testo trascritto, senza commenti e senza aggiungere nulla.",
            "Trascrivi il testo di questa immagine.", immagineBase64, null, true, ct);

    private async Task<string?> Chiedi(string modello, string sistema, string utente, string? immagine, JsonNode? formato, bool registra, CancellationToken ct)
    {
        var file = Path.Combine(Cartella, Impronta(sistema, utente, immagine, formato) + ".json");
        if (registra && UsaSalvate && File.Exists(file))
        {
            var salvata = JsonSerializer.Deserialize<Registrata>(await File.ReadAllTextAsync(file, ct), Web);
            if (salvata is not null)
            {
                await Task.Delay(AttesaRegistrate, ct);
                return salvata.Risposta;
            }
        }

        var messaggioUtente = new JsonObject { ["role"] = "user", ["content"] = utente };
        if (immagine is not null) messaggioUtente["images"] = new JsonArray(immagine);

        var richiesta = new JsonObject
        {
            ["model"] = modello,
            ["stream"] = false,
            ["keep_alive"] = "60m",
            ["options"] = new JsonObject { ["temperature"] = 0, ["num_ctx"] = 8192 },
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = sistema },
                messaggioUtente)
        };
        if (formato is not null) richiesta["format"] = formato.DeepClone();

        try
        {
            using var risposta = await http.PostAsJsonAsync("api/chat", richiesta, ct);
            risposta.EnsureSuccessStatusCode();
            var json = await risposta.Content.ReadFromJsonAsync<JsonElement>(ct);
            var contenuto = json.GetProperty("message").GetProperty("content").GetString();
            if (registra && SalvaNuove && !string.IsNullOrWhiteSpace(contenuto))
            {
                var domanda = immagine is not null ? "[immagine] " + utente : utente;
                var registrata = new Registrata(modello, DateTime.Now, domanda.Length > 200 ? domanda[..200] + "…" : domanda, contenuto);
                await File.WriteAllTextAsync(file, JsonSerializer.Serialize(registrata, Leggibile), ct);
            }
            return contenuto;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            log.LogWarning("AI non disponibile ({Modello}): {Errore}", modello, e.Message);
            return null;
        }
    }

    /// <summary>Impronta della domanda: le stesse istruzioni, lo stesso testo e la stessa immagine danno lo stesso file.</summary>
    private static string Impronta(string sistema, string utente, string? immagine, JsonNode? formato)
    {
        var testo = string.Join("\u001F", sistema, utente, immagine ?? "", formato?.ToJsonString() ?? "");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(testo)))[..32].ToLowerInvariant();
    }
}
