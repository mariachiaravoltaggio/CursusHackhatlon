using System.Text.Json;
using CursusVerify;

// Dove sono dati e pagine: di solito nella cartella da cui si avvia l'app ("dotnet run" nel progetto,
// oppure doppio clic sull'eseguibile della versione pronta). Se lì non ci sono, si cercano accanto
// all'eseguibile (versione pronta avviata da un'altra cartella).
static bool HaIDati(string cartella) => File.Exists(Path.Combine(cartella, "Data", "registro.json"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = !HaIDati(Directory.GetCurrentDirectory()) && HaIDati(AppContext.BaseDirectory) ? AppContext.BaseDirectory : null
});

// Dati sintetici, modificabili senza toccare il codice.
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var cartellaDati = Path.Combine(builder.Environment.ContentRootPath, "Data");
T Carica<T>(string file) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(cartellaDati, file)), json)!;

var registro = Carica<List<Farmacia>>("registro.json");
var regole = Carica<Regole>("regole.json");
var cartellaSiti = Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "sim");

// AI locale: il modello gira su questo computer, nessun testo viene inviato fuori.
builder.Services.AddHttpClient<Ollama>(c =>
{
    c.BaseAddress = new Uri(builder.Configuration["Ollama:Url"] ?? "http://localhost:11434/");
    c.Timeout = TimeSpan.FromMinutes(4);
});
builder.Services.AddTransient(sp => new Verificatore(registro, regole, cartellaSiti, sp.GetRequiredService<Ollama>()));
builder.Services.AddTransient<Access>();
builder.Services.AddTransient<Riuso>();
builder.Services.AddHttpClient<Studi>(c => c.DefaultRequestHeaders.UserAgent.ParseAdd("CursusDemo/1.0"));
// Gazzetta Ufficiale: si leggono le pagine pubbliche della Serie Generale per trovare l'avviso AIFA.
builder.Services.AddHttpClient<Gazzetta>(c =>
{
    c.BaseAddress = new Uri("https://www.gazzettaufficiale.it/");
    c.DefaultRequestHeaders.UserAgent.ParseAdd("CursusDemo/1.0");
    c.Timeout = TimeSpan.FromMinutes(3);
});
var malattie = Carica<List<Malattia>>("malattie.json");

var app = builder.Build();

// L'app si apre sempre su Cursus Access, dalla prima sezione.
// Cursus Verify resta su /index.html (e su /?q=… per i collegamenti diretti).
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path == "/" && !ctx.Request.QueryString.HasValue)
    {
        ctx.Response.Redirect("/access/");
        return;
    }
    await next();
});

app.UseDefaultFiles();
// no-cache: il browser ricontrolla ogni volta pagine, CSS e script, così vede subito le modifiche (con l'ETag non li riscarica se non sono cambiati).
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });

// ---- Cursus Verify ----
app.MapGet("/api/registro", () => registro);

app.MapPost("/api/verifica", async (Richiesta richiesta, Verificatore verificatore, CancellationToken ct) =>
    string.IsNullOrWhiteSpace(richiesta.Testo)
        ? Results.BadRequest(new { errore = "Incolla un link o il testo di un annuncio." })
        : Results.Ok(await verificatore.Verifica(richiesta.Testo, ct)));

app.MapPost("/api/verifica-immagine", async (RichiestaImmagine richiesta, Verificatore verificatore, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(richiesta.ImmagineBase64))
        return Results.BadRequest(new { errore = "Carica un'immagine." });
    var risultato = await verificatore.VerificaImmagine(richiesta.ImmagineBase64, ct);
    return risultato is null
        ? Results.Json(new { errore = "Non riesco a leggere l'immagine. Prova a incollare il testo dell'annuncio." }, statusCode: 503)
        : Results.Ok(risultato);
});

// ---- Cursus Access ----

app.MapPost("/api/access/analizza", async (RichiestaDetermina richiesta, Access access, CancellationToken ct) =>
    string.IsNullOrWhiteSpace(richiesta.Testo)
        ? Results.BadRequest(new { errore = "Incolla il testo della determina." })
        : Results.Ok(await access.Analizza(richiesta.Testo, ct)));

// Cosa posso fare intanto: studi clinici aperti in Italia (registro pubblico).
app.MapGet("/api/access/malattie", () => malattie.Select(m => new { m.Chiave, m.Nome }));

app.MapGet("/api/access/studi", async (string malattia, Studi studi, CancellationToken ct) =>
    malattie.Find(m => m.Chiave == malattia) is not { } m ? Results.NotFound()
    : await studi.Cerca(m, ct) is { } ricerca ? Results.Ok(ricerca)
    : Results.Json(new { errore = "Il registro degli studi non risponde e non c'è una copia salvata." }, statusCode: 503));

app.MapGet("/api/access/studi/{nct}/medico", async (string nct, string malattia, Studi studi, CancellationToken ct) =>
    malattie.Find(m => m.Chiave == malattia) is not { } m || !System.Text.RegularExpressions.Regex.IsMatch(nct, @"^NCT\d{8}$") ? Results.NotFound()
    : await studi.PerIlMedico(m, nct, ct) is { } scheda ? Results.Ok(scheda) : Results.NotFound());

app.MapPost("/api/access/studi/{nct}/spiega", async (string nct, string malattia, Studi studi, CancellationToken ct) =>
    malattie.Find(m => m.Chiave == malattia) is not { } m || !System.Text.RegularExpressions.Regex.IsMatch(nct, @"^NCT\d{8}$") ? Results.NotFound()
    : await studi.Spiega(m, nct, ct) is { } spiegazione ? Results.Ok(spiegazione)
    : Results.Json(new { errore = "L'AI non è riuscita a spiegare questo studio." }, statusCode: 503));

// Accesso dimostrativo: cartelle cliniche inventate. Nessun dato sanitario reale.
var pazienti = Carica<List<Paziente>>("pazienti.json");
app.MapGet("/api/access/pazienti", () => pazienti);

app.MapPost("/api/access/studi/{nct}/confronta", async (string nct, string malattia, RichiestaConfronto richiesta, Studi studi, CancellationToken ct) =>
    malattie.Find(m => m.Chiave == malattia) is not { } m || pazienti.Find(p => p.Chiave == richiesta.Paziente) is not { } paziente
        || !System.Text.RegularExpressions.Regex.IsMatch(nct, @"^NCT\d{8}$") ? Results.NotFound()
    : await studi.Confronta(m, nct, paziente, ct) is { } confronto ? Results.Ok(confronto)
    : Results.Json(new { errore = "L'AI non è riuscita a fare il confronto." }, statusCode: 503));

// Dal lato Regione al lato paziente: la spiegazione in parole semplici, pubblicata dopo la rilettura.
// Una pubblicazione per ogni cura e Regione: restano salvate anche dopo un riavvio.
var filePubblicato = Path.Combine(cartellaDati, "pubblicati.json");
List<Pubblicazione> Pubblicati() => File.Exists(filePubblicato) ? Carica<List<Pubblicazione>>("pubblicati.json") : [];
app.MapGet("/api/access/pubblicato", () => Pubblicati());

app.MapPost("/api/access/pubblica", (Pubblicazione p) =>
{
    if (string.IsNullOrWhiteSpace(p.InParoleSemplici) || p.InParoleSemplici.Length > 3000 || string.IsNullOrWhiteSpace(p.Farmaco))
        return Results.BadRequest(new { errore = "Manca il testo da pubblicare." });
    var pubblicata = p with { DaPreparare = [.. (p.DaPreparare ?? []).Take(10)], Quando = DateTime.Now };
    var tutte = Pubblicati().Where(x => x.Farmaco != p.Farmaco || x.Regione != p.Regione).Append(pubblicata).ToList();
    File.WriteAllText(filePubblicato, JsonSerializer.Serialize(tutte, json));
    return Results.Ok(pubblicata);
});

// Anagrafica della Regione: letta a ogni richiesta, così si può completare il file senza riavviare.
app.MapGet("/api/access/anagrafica", (string regione) =>
    Carica<Dictionary<string, Anagrafica>>("anagrafiche.json").TryGetValue(regione, out var a) ? Results.Ok(a) : Results.Ok(new { }));

// La bozza della nota regionale: da zero (schema standard + dati della determina) o dall'atto più veloce.
app.MapPost("/api/access/bozza", async (RichiestaBozza richiesta, Riuso riuso, Access access, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(richiesta.Regione) || richiesta.Regione.Length > 40)
        return Results.BadRequest(new { errore = "Scegli una Regione." });
    var regione = richiesta.Regione.Trim();

    // Cura non ancora pubblicata: la nota nasce dallo schema e dall'esito di AIFA, prima dell'avviso in Gazzetta.
    // Se però l'operatore ha allegato la determina, vale quella.
    if (string.IsNullOrWhiteSpace(richiesta.Determina)
        && Carica<List<Percorso>>("percorsi.json").Find(p => p.Chiave == richiesta.Cura && p.Anticipazione is not null) is { } inArrivo)
        return Results.Ok(riuso.DaSchema(regione, await access.Anticipa(inArrivo, ct), "", richiesta.Anagrafica, anticipata: true));

    if (richiesta.Origine == "atto")
        return Results.Ok(riuso.DaAtto(regione, richiesta.Anagrafica));

    // Da zero servono i dati del farmaco: si leggono dalla determina della cura (o da quella allegata).
    // Lo stesso testo che legge il pacchetto (senza spazi ai bordi): così la lettura dell'AI è la stessa.
    var determina = (string.IsNullOrWhiteSpace(richiesta.Determina) ? Determina(richiesta.Cura) : richiesta.Determina)?.Trim();
    if (determina is null) return Results.BadRequest(new { errore = "Per questa cura non c'è ancora una determina: allegala nella tappa 1." });
    return Results.Ok(riuso.DaSchema(regione, await access.Analizza(determina, ct), determina, richiesta.Anagrafica));
});

// L'operatore allega a mano la determina (testo o PDF): se ne estrae il testo, che poi legge l'AI.
app.MapPost("/api/access/allega", async (IFormFile file) =>
{
    if (file.Length is 0 or > 8_000_000)
        return Results.BadRequest(new { errore = "Il file è vuoto o supera gli 8 MB." });
    if (Path.GetExtension(file.FileName).ToLowerInvariant() is not (".pdf" or ".txt"))
        return Results.BadRequest(new { errore = "Si possono allegare solo PDF o file di testo (.txt)." });
    string testo;
    try
    {
        await using var flusso = file.OpenReadStream();
        if (file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            using var memoria = new MemoryStream();
            await flusso.CopyToAsync(memoria);
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(memoria.ToArray());
            testo = string.Join("\n\n", pdf.GetPages().Select(p =>
                UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(p)));
        }
        else
        {
            using var lettore = new StreamReader(flusso);
            testo = await lettore.ReadToEndAsync();
        }
    }
    catch (Exception e) when (e is not OperationCanceledException)
    {
        return Results.BadRequest(new { errore = "Non riesco a leggere questo file. Prova con un PDF non protetto o con un file di testo." });
    }
    testo = testo.Trim();
    return testo.Length < 200
        ? Results.BadRequest(new { errore = "Nel file non c'è testo leggibile: forse è una scansione. Serve un PDF con testo o un file di testo." })
        : Results.Ok(new { nome = Path.GetFileName(file.FileName), testo });
}).DisableAntiforgery();

// Il pacchetto anticipato: le carte preparate dall'esito di AIFA, senza aspettare la determina.
app.MapPost("/api/access/anticipa", async (RichiestaAnticipo richiesta, Access access, CancellationToken ct) =>
    Carica<List<Percorso>>("percorsi.json").Find(p => p.Chiave == richiesta.Cura && p.Anticipazione is not null) is { } inArrivo
        ? Results.Ok(await access.Anticipa(inArrivo, ct))
        : Results.NotFound());

// La determina di una cura già pubblicata: Data/determine/<cura>.txt, letta a ogni richiesta.
string? Determina(string? cura)
{
    if (string.IsNullOrWhiteSpace(cura) || !System.Text.RegularExpressions.Regex.IsMatch(cura, "^[a-z0-9-]{1,60}$")) return null;
    var file = Path.Combine(cartellaDati, "determine", cura + ".txt");
    return File.Exists(file) ? File.ReadAllText(file) : null;
}
app.MapGet("/api/access/determina", (string cura) => Determina(cura) is { } testo ? Results.Text(testo) : Results.NotFound());

app.MapGet("/api/access/caso-reale", () =>
{
    if (!File.Exists(Path.Combine(cartellaDati, "caso-reale.json"))) return Results.NotFound();
    var caso = Carica<CasoReale>("caso-reale.json");
    var tappe = caso.Tappe.OrderBy(t => t.Data).ToList();
    return Results.Ok(new
    {
        caso.Titolo, caso.PrincipioAttivo, caso.Gazzetta, caso.Nota, caso.NotaRegioni,
        Tappe = tappe.Select((t, i) => new
        {
            t.Data, t.Evento, t.Fonte, t.Url, t.Fase, t.Access,
            GiorniDallaPrecedente = i == 0 ? (int?)null : t.Data.DayNumber - tappe[i - 1].Data.DayNumber
        }),
        GiorniEuropaGazzetta = tappe.Count > 0 ? caso.Gazzetta.DayNumber - tappe[0].Data.DayNumber : (int?)null,
        Regioni = caso.Regioni.OrderBy(r => r.Data).Select(r => new
        {
            r.Regione, r.Atto, r.Data, r.Url, r.Tipo, r.Avviso, r.UrlAvviso, Fatti = r.Fatti ?? [],
            GiorniDallaGazzetta = r.Data.DayNumber - caso.Gazzetta.DayNumber
        })
    });
});

// L'avviso AIFA in Gazzetta per le cure non ancora pubblicate. ?forza=true rilegge subito.
app.MapGet("/api/access/gazzetta", async (bool? forza, Gazzetta gazzetta, CancellationToken ct) =>
{
    var cure = Carica<List<Percorso>>("percorsi.json")
        .Where(p => p.Anticipazione is not null && !string.IsNullOrWhiteSpace(p.NomeCommerciale))
        .Select(p => (p.Chiave, p.NomeCommerciale!)).ToList();
    return await gazzetta.Controlla(cure, forza == true, ct);
});

// Le cure in percorso (tutte reali): percorsi.json più il caso reale, ognuna con le sue tappe e i giorni tra una e l'altra.
app.MapGet("/api/access/percorsi", () =>
{
    var oggi = DateOnly.FromDateTime(DateTime.Today);
    var reale = Carica<CasoReale>("caso-reale.json");
    var atti = reale.Regioni.Select(r => r.Regione).Distinct().Count();
    var tutti = Carica<List<Percorso>>("percorsi.json");
    // Estremi della pubblicazione del caso reale, dalle sue tappe pubbliche.
    var tappaGu = reale.Tappe.First(t => t.Fase == "Gazzetta Ufficiale");
    var tappaDet = reale.Tappe.First(t => t.Evento.StartsWith("Determina AIFA"));
    var inGazzetta = new InGazzetta(int.Parse(System.Text.RegularExpressions.Regex.Match(tappaGu.Evento, @"n\. (\d+)").Groups[1].Value),
        reale.Gazzetta, tappaDet.Evento, tappaDet.Data, tappaGu.Url, SoloAvviso: false);
    tutti.Add(new Percorso("tirzepatide", reale.PrincipioAttivo, "Diabete di tipo 2 non adeguatamente controllato",
        "In Gazzetta: tocca alle Regioni",
        $"Rimborsato dal {reale.Gazzetta.AddDays(1):dd/MM/yyyy}. Atti trovati per {atti} Regioni: se la tua non ha ancora un atto, puoi partire da quello della Regione più veloce.",
        false, null,
        [.. reale.Tappe.Select(t => new TappaPercorso(t.Data, t.Evento, t.Fase, t.Fonte, t.Url))], "diabete-tipo-2",
        $"È rimborsato dal Servizio sanitario dal {reale.Gazzetta.AddDays(1):dd/MM/yyyy}. Se pensi che possa riguardarti, parlane con il tuo medico.",
        InGazzetta: inGazzetta));

    return tutti
        .OrderByDescending(p => p.Urgente).ThenByDescending(p => p.Tappe.Max(t => t.Data))
        .Select(p =>
        {
            var tappe = p.Tappe.OrderBy(t => t.Data).ToList();
            return new
            {
                p.Chiave, p.PrincipioAttivo, p.NomeCommerciale, p.Indicazione, p.Stato, p.Azione, p.Urgente, p.Prossima, p.Malattia, p.PerIlPaziente,
                PrimaDellaGazzetta = p.Anticipazione is not null,
                ConAttiRegionali = p.Chiave == "tirzepatide",
                Esito = p.Anticipazione is { } a ? new { a.FonteEsito, a.UrlEsito, a.DataCda } : null,
                p.InGazzetta,
                ValidoDal = p.InGazzetta?.DataGazzetta.AddDays(1),
                NessunAtto = p.NessunAtto ?? [],
                GiorniDallUltimaTappa = oggi.DayNumber - tappe[^1].Data.DayNumber,
                Tappe = tappe.Select((t, i) => new
                {
                    t.Data, t.Evento, t.Fase, t.Fonte, t.Url,
                    GiorniDallaPrecedente = i == 0 ? (int?)null : t.Data.DayNumber - tappe[i - 1].Data.DayNumber
                })
            };
        });
});

app.Run();
