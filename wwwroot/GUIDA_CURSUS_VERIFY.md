# Cursus: guida completa a Cursus Verify

Questa guida descrive come sono costruiti il frontend e il backend della pagina
`wwwroot/index.html` ("Compro online: è sicuro?"). È una guida didattica basata
sul codice reale: serve a ricostruire la pagina da sola.

Le parti comuni con Cursus Access sono spiegate per esteso in
`GUIDA_CURSUS_ACCESS.md`: lo stile di `cursus.css` e `shell.css` (capitolo 8),
il menu laterale (capitolo 10) e `info.js` (capitolo 20). Qui sono solo
richiamate. L'avvio di `Program.cs` e `Ollama.cs` con le risposte registrate,
invece, sono descritti in questa guida (capitoli 4 e 5).

## 1. Cosa fa

L'utente incolla un link, il testo di un annuncio oppure carica uno screenshot.
L'app risponde con un **semaforo** (verde, giallo, rosso), l'elenco dei
controlli fatti e, se è rosso, il testo di una segnalazione già pronta.

Principio del progetto: **il rosso nasce solo da fatti verificabili** (elenco
delle farmacie, logo, parole nel testo). L'AI legge l'annuncio e aggiunge
segnali, ma ogni suo segnale deve citare parole che esistono davvero nel testo
e la spiegazione non la scrive lei.

```text
Browser (wwwroot/index.html)
  -> POST /api/verifica            { testo }
  -> POST /api/verifica-immagine   { immagineBase64 }
  -> Program.cs
  -> Verificatore
       link     -> VerificaSito      (solo regole, niente AI)
       testo    -> VerificaAnnuncio  (regole + AI)
       immagine -> Ollama.LeggiImmagine, poi VerificaAnnuncio
  -> Ollama: risposta registrata in Data/risposte-ai/ oppure modello vero
  -> Risultato (JSON)
  -> mostra(r) costruisce il semaforo
```

## 2. File coinvolti

```text
Cursus/
├── Program.cs                      avvio, servizi ed endpoint
├── Verificatore.cs                 record + classe Verificatore
├── Ollama.cs                       AI locale (ChiediJson, LeggiImmagine) e risposte registrate
├── appsettings.json                porta (Urls) ed eventuale sezione Ollama
├── pubblica.ps1                    crea gli zip pronti da avviare
├── CursusVerify.csproj
├── Data/
│   ├── registro.json               elenco simulato delle farmacie autorizzate
│   ├── regole.json                 farmaci con ricetta e segnali di truffa
│   └── risposte-ai/                risposte del modello registrate (un file per domanda)
└── wwwroot/
    ├── index.html                  la pagina di questa guida
    ├── registro/index.html         l'elenco simulato, dove porta il logo
    ├── sim/
    │   ├── sim.css                 stile dei siti simulati
    │   ├── logo-simulato.svg       il "logo comune" finto
    │   ├── farmacia-del-corso.example/index.html   autorizzata, logo autentico
    │   ├── farmacia-sole.example/index.html        autorizzata, senza logo
    │   ├── farmaci-rapidi-shop.example/index.html  non autorizzata, logo copiato
    │   └── annuncio-social.png     lo screenshot di esempio
    ├── cursus.css, shell.css, info.js              comuni con Access
```

Il nome della cartella di ogni sito simulato **è** il suo dominio: è così che
il backend trova la pagina da leggere.

## 3. I dati

`Data/registro.json` → `List<Farmacia>`

```json
{ "dominio": "farmacia-del-corso.example", "nome": "Farmacia del Corso",
  "comune": "Roma", "codice": "SIM-0001" }
```

`Data/regole.json` → `Regole`

```json
{ "farmaciConRicetta": [ { "chiave": "glp-1", "descrizione": "un farmaco GLP-1 per diabete e obesità" } ],
  "segnaliTruffa":     [ { "chiave": "solo oggi", "spiegazione": "Mette fretta («solo oggi»): una farmacia non vende così." } ] }
```

Le `chiave` sono scritte in minuscolo perché vengono cercate nel testo
trasformato in minuscolo (`testo.ToLowerInvariant().Contains(chiave)`). Una
chiave può essere un pezzo di parola: `criptovalut` trova "criptovalute" e
"criptovaluta". Per aggiungere una regola basta aggiungere una riga al file
(viene letto all'avvio: serve riavviare).

`Data/risposte-ai/` non si scrive a mano: la riempie `Ollama.cs`, un file JSON
per ogni domanda fatta al modello vero (vedi capitolo 5). Il nome del file è
l'impronta della domanda; dentro c'è il record `Registrata`:

| Campo | Contenuto |
|---|---|
| `modello` | il modello che ha risposto |
| `quando` | data e ora della risposta |
| `domanda` | l'inizio della domanda (al massimo 200 caratteri), per riconoscerla a occhio |
| `risposta` | il testo restituito dal modello |

Le risposte usate negli esempi della pagina sono già in questa cartella: così la
demo si vede uguale anche su un computer senza Ollama.

## 4. Backend: `Program.cs`

### Avvio

```csharp
static bool HaIDati(string cartella) => File.Exists(Path.Combine(cartella, "Data", "registro.json"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = !HaIDati(Directory.GetCurrentDirectory()) && HaIDati(AppContext.BaseDirectory) ? AppContext.BaseDirectory : null
});
```

La cartella di lavoro è quella da cui si avvia l'app, se contiene i dati (con
`dotnet run` è il progetto). Nella versione pronta da avviare (creata da
`pubblica.ps1`) `Data/` e `wwwroot/` stanno accanto all'eseguibile: se l'app
viene avviata da un'altra cartella, si usa quella dell'eseguibile.

```csharp
var registro = Carica<List<Farmacia>>("registro.json");
var regole = Carica<Regole>("regole.json");
var cartellaSiti = Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "sim");

builder.Services.AddHttpClient<Ollama>(c =>
{
    c.BaseAddress = new Uri(builder.Configuration["Ollama:Url"] ?? "http://localhost:11434/");
    c.Timeout = TimeSpan.FromMinutes(4);
});
builder.Services.AddTransient(sp => new Verificatore(registro, regole, cartellaSiti, sp.GetRequiredService<Ollama>()));
```

`Verificatore` non si può registrare con `AddTransient<Verificatore>()` perché
tre dei suoi parametri (`registro`, `regole`, `cartellaSiti`) non sono servizi
ma valori già caricati. Per questo si usa la forma con la **funzione di
creazione**: `sp` è il contenitore dei servizi, da cui si prende solo `Ollama`.

Dopo `builder.Build()`:

```csharp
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
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });
```

| Pezzo | Effetto |
|---|---|
| reindirizzamento | `/` apre Cursus Access; Verify resta su `/index.html`, e `/?q=…` (con parametri) non viene reindirizzato |
| `UseDefaultFiles` | `/registro/` → `/registro/index.html` |
| `UseStaticFiles` con `no-cache` | il browser ricontrolla ogni volta pagine, CSS e script: vede subito le modifiche, e grazie all'ETag non li riscarica se non sono cambiati |

La porta non è nel codice: sta in `appsettings.json` (`"Urls": "http://localhost:5219"`).

### Configurazione

Senza configurazione valgono i valori predefiniti scritti nel codice. Si
cambiano aggiungendo la sezione `Ollama` in `appsettings.json`:

| Chiave | Predefinito | Uso |
|---|---|---|
| `Urls` | `http://localhost:5219` (già nel file) | indirizzo dell'app |
| `Ollama:Url` | `http://localhost:11434/` | dove risponde Ollama |
| `Ollama:ModelloTesto` | `qwen3-vl:4b-instruct` | modello per `ChiediJson` |
| `Ollama:ModelloImmagini` | `qwen3-vl:4b-instruct` | modello per `LeggiImmagine` |
| `Ollama:Risposte` | registrate | `registrate` non salva le domande nuove; `registra` le salva (per preparare la demo); `vere` chiede sempre al modello e aggiorna le risposte salvate |
| `Ollama:AttesaSecondi` | `3` | attesa prima di dare una risposta registrata |

### Gli endpoint

```csharp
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
        ? Results.Json(new { errore = "Non riesco a leggere l'immagine. ..." }, statusCode: 503)
        : Results.Ok(risultato);
});
```

| Metodo | Endpoint | Body | Risposta |
|---|---|---|---|
| GET | `/api/registro` | — | elenco delle farmacie |
| POST | `/api/verifica` | `{ testo }` | `Risultato` (400 se vuoto) |
| POST | `/api/verifica-immagine` | `{ immagineBase64 }` | `Risultato` (400 se vuoto, 503 se l'AI non legge) |

Differenza importante: `/api/verifica` funziona anche senza AI (restano le
regole); `/api/verifica-immagine` no, perché senza AI il testo dell'immagine
non si può leggere. "Senza AI" vuol dire: Ollama spento **e** nessuna risposta
registrata per quella domanda. Lo screenshot di esempio ha la sua risposta
registrata, quindi funziona anche senza Ollama.

## 5. Backend: `Verificatore.cs` e `Ollama.cs`

### I record

```csharp
public record Richiesta(string? Testo);
public record RichiestaImmagine(string? ImmagineBase64);
public record Farmacia(string Dominio, string Nome, string Comune, string Codice);
public record VoceFarmaco(string Chiave, string Descrizione);
public record Segnale(string Chiave, string Spiegazione);
public record Regole(List<VoceFarmaco> FarmaciConRicetta, List<Segnale> SegnaliTruffa);

public record Controllo(string Esito, string Testo, string Fonte = "regola");
//  Esito: "ok" | "attenzione" | "pericolo"      Fonte: "regola" | "ai"

public record Risultato(
    string Semaforo,          // "verde" | "giallo" | "rosso"
    string Titolo,
    string Consiglio,
    string Tipo,              // "sito" | "annuncio"
    string? Dominio,
    List<Controllo> Controlli,
    string? Segnalazione,     // solo se rosso
    string? TestoLetto = null);   // solo per gli screenshot

public record SegnaleAi(string Citazione, string Categoria);
public record LetturaAi(List<SegnaleAi> Segnali);
```

Tutta la logica gira attorno a una lista di `Controllo`: ogni verifica ne
aggiunge uno, e alla fine `Componi` guarda la lista e decide il colore.

### La classe

```csharp
public partial class Verificatore(List<Farmacia> registro, Regole regole,
                                  string cartellaSitiSimulati, Ollama ollama)
```

`partial` perché usa `[GeneratedRegex]`.

| Metodo | Visibilità | Cosa fa |
|---|---|---|
| `Verifica(input, ct)` | pubblico | decide se l'input è un link o un testo |
| `VerificaImmagine(immagineBase64, ct)` | pubblico | fa trascrivere l'immagine e poi verifica il testo |
| `VerificaSito(dominio)` | privato | elenco, logo, testo della pagina |
| `VerificaAnnuncio(testo, ct)` | privato | regole + lettura dell'AI |
| `ControllaTesto(testo, controlli, soggetto)` | privato | farmaci con ricetta e segnali di truffa |
| `Componi(tipo, dominio, controlli)` | privato statico | semaforo, titolo, consiglio, segnalazione |

### `Verifica`: link o annuncio?

```csharp
[GeneratedRegex(@"^(?:https?://)?(?:www\.)?([a-z0-9-]+(?:\.[a-z0-9-]+)+)(?:[/?#]\S*)?$", RegexOptions.IgnoreCase)]
private static partial Regex RegexIndirizzo();

public async Task<Risultato> Verifica(string input, CancellationToken ct)
{
    input = input.Trim();
    var m = RegexIndirizzo().Match(input);
    return m.Success
        ? VerificaSito(m.Groups[1].Value.ToLowerInvariant())
        : await VerificaAnnuncio(input, ct);
}
```

La regex, pezzo per pezzo:

| Pezzo | Significato |
|---|---|
| `^ … $` | l'input intero deve essere un indirizzo (niente spazi, niente frasi) |
| `(?:https?://)?` | `http://` o `https://`, facoltativo |
| `(?:www\.)?` | `www.`, facoltativo |
| `([a-z0-9-]+(?:\.[a-z0-9-]+)+)` | **gruppo 1 = il dominio**: almeno due parti separate da un punto |
| `(?:[/?#]\S*)?` | percorso, query o ancora, facoltativi |

`(?: … )` è un gruppo che non viene numerato: così il dominio resta il gruppo 1.

Questa regex è anche una protezione: il dominio finisce in un percorso di file
(`Path.Combine(cartellaSitiSimulati, dominio, "index.html")`) e può contenere
solo lettere, cifre, trattini e punti singoli, quindi non può "uscire" dalla
cartella con `..` o `/`.

### `VerificaSito`: quattro controlli

1. **Elenco.** Il dominio è in `registro`? `ok` oppure `pericolo`.
2. **Pagina.** Se `wwwroot/sim/<dominio>/index.html` non esiste si aggiunge un
   `attenzione` ("questa demo legge solo i siti simulati") e ci si ferma.
3. **Logo comune.** Si cerca nell'HTML un link che contiene l'immagine con
   classe `logo-comune`:

   ```csharp
   [GeneratedRegex(@"<a\b[^>]*\bhref=""([^""]*)""[^>]*>\s*<img\b[^>]*\bclass=""[^""]*\blogo-comune\b", RegexOptions.IgnoreCase)]
   private static partial Regex RegexLogo();
   ```

   Dall'`href` si estrae `?dominio=…` con una seconda regex
   (`RegexDominioScheda`) e si confronta:

   | Caso | Controllo |
   |---|---|
   | nessun logo | `attenzione`: manca il logo obbligatorio |
   | il logo porta alla scheda di questo dominio **e** il sito è nell'elenco | `ok`: autentico |
   | porta alla scheda di un'altra farmacia dell'elenco | `pericolo`: copiato |
   | non porta a nessuna scheda | `pericolo`: falso |

   È l'idea centrale: un logo si copia in un secondo, ma il clic rivela a quale
   farmacia appartiene davvero.
4. **Testo.** Si tolgono i tag (`RegexTag`: prima `<script>` e `<style>` con
   tutto il contenuto, poi ogni altro tag), si decodificano le entità con
   `WebUtility.HtmlDecode` e si chiama `ControllaTesto(testo, controlli, "Vende")`.

`VerificaSito` non è `async` e non usa l'AI: la risposta è immediata.

### `ControllaTesto`: le regole

```csharp
var t = testo.ToLowerInvariant();
var farmaci = regole.FarmaciConRicetta.Where(f => t.Contains(f.Chiave)).ToList();
foreach (var descrizione in farmaci.Select(f => f.Descrizione).Distinct())
    controlli.Add(new("pericolo", $"{soggetto} {descrizione}: richiede la ricetta e online non si può vendere."));

var segnali = regole.SegnaliTruffa.Where(s => t.Contains(s.Chiave)).ToList();
var esito = farmaci.Count > 0 ? "pericolo" : "attenzione";
foreach (var s in segnali.Take(2)) controlli.Add(new(esito, s.Spiegazione));
if (segnali.Count > 2) controlli.Add(new(esito, /* "C'è anche un altro…" / "Ci sono anche altri N…" */));

return (farmaci.Count > 0, [.. farmaci.Select(f => f.Chiave), .. segnali.Select(s => s.Chiave)]);
```

Da ricordare:

- `Distinct()` sulle descrizioni: `glp-1` e `glp1` hanno la stessa descrizione
  e producono una riga sola;
- un farmaco con ricetta è sempre `pericolo`;
- un segnale di truffa **da solo** è `attenzione`; diventa `pericolo` solo se
  nel testo c'è anche un farmaco con ricetta;
- si mostrano al massimo due segnali per esteso, gli altri si contano;
- il metodo restituisce una **tupla**: se c'è un farmaco con ricetta e
  l'elenco delle chiavi trovate (serve dopo, per non ripetersi con l'AI).

### `VerificaAnnuncio`: regole + AI

```csharp
var controlli = new List<Controllo>();
var (conRicetta, chiaviTrovate) = ControllaTesto(testo, controlli, soggetto: "Propone");

var lettura = await ollama.ChiediJson<LetturaAi>(IstruzioniLettura, testo, SchemaLettura, ct);
```

Lo schema obbliga il modello a rispondere con una lista di
`{ citazione, categoria }`, dove `categoria` è un `enum` di sette valori:
`promessa_miracolosa`, `fretta`, `prezzo_stracciato`, `senza_ricetta`,
`pagamento_insolito`, `vendita_in_privato`, `falsa_autorita`.

Poi la risposta passa da cinque filtri, in catena con LINQ:

```csharp
var nuovi = segnali
    .Where(s => !string.IsNullOrWhiteSpace(s.Citazione) && SpiegazioniAi.ContainsKey(s.Categoria ?? ""))
    .Select(s => s with { Citazione = s.Citazione.Trim().Trim('"', '«', '»', '.', ' ') })
    .Where(s => s.Citazione.Length is >= 4 and <= 60 && t.Contains(s.Citazione.ToLowerInvariant()))
    .Where(s => !chiaviTrovate.Any(k => s.Citazione.Contains(k, StringComparison.OrdinalIgnoreCase)))
    .DistinctBy(s => s.Citazione.ToLowerInvariant())
    .Take(3);
```

| Filtro | Perché |
|---|---|
| categoria conosciuta | la spiegazione viene dal dizionario `SpiegazioniAi`, scritto a mano |
| citazione tra 4 e 60 caratteri | una frase intera copiata non spiega niente |
| **la citazione esiste nel testo** | antidoto alle invenzioni dell'AI |
| non contiene una chiave già trovata dalle regole | niente doppioni |
| senza ripetizioni, al massimo 3 | poche righe leggibili |

Ogni segnale rimasto diventa un `Controllo` con `Fonte = "ai"` e testo
`«citazione»: spiegazione`. L'esito è `pericolo` se le regole avevano trovato un
farmaco con ricetta, altrimenti `attenzione`: **l'AI da sola non può far
diventare rosso il semaforo**.

In fondo si aggiunge sempre un `attenzione`: "Dal solo testo non si può sapere
chi vende". Per questo un annuncio non è mai verde.

Se l'AI non risponde (`lettura` è `null`) si salta solo questo passaggio: il
`Risultato` contiene le sole regole, e nel JSON non c'è nessun campo che lo
dica. I controlli letti dall'AI si riconoscono solo da `fonte: "ai"`.

### `VerificaImmagine`

```csharp
var testo = await ollama.LeggiImmagine(immagineBase64, ct);
if (string.IsNullOrWhiteSpace(testo)) return null;
var risultato = await VerificaAnnuncio(testo.Trim(), ct);
return risultato with { TestoLetto = testo.Trim() };
```

Due chiamate al modello: una per trascrivere, una per leggere l'annuncio.
`TestoLetto` torna al frontend, così l'utente vede cosa è stato letto.

In `Ollama.cs` l'immagine viaggia nel messaggio dell'utente:
`messaggioUtente["images"] = new JsonArray(immagine)` (solo la parte base64,
senza il prefisso `data:image/…;base64,`).

### `Ollama.cs`: le risposte registrate

```csharp
public class Ollama(HttpClient http, IConfiguration config, IWebHostEnvironment ambiente, ILogger<Ollama> log)
```

| Membro | Cosa fa |
|---|---|
| `ChiediJson<T>(sistema, utente, schemaJson, ct, registra = true)` | risposta JSON conforme a uno schema, deserializzata in `T` (usato da `VerificaAnnuncio`) |
| `LeggiImmagine(immagineBase64, ct)` | trascrive il testo di un'immagine (usato da `VerificaImmagine`) |
| `Chiedi(...)` (privato) | cerca la risposta registrata, altrimenti chiama `POST api/chat` |
| `Impronta(...)` (privato statico) | l'impronta SHA-256 della domanda |
| `AttesaRegistrate` | quanto si aspetta prima di dare una risposta registrata |

Ogni domanda ha un'**impronta**: istruzioni, testo, immagine e schema, uniti e
passati a SHA-256.

```csharp
var testo = string.Join("\u001F", sistema, utente, immagine ?? "", formato?.ToJsonString() ?? "");
return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(testo)))[..32].ToLowerInvariant();
```

Il file `Data/risposte-ai/<impronta>.json` è la risposta a quella domanda. Si
tengono i primi 32 caratteri esadecimali dell'impronta. `\u001F` è un
separatore che non compare nei testi: così "ab" + "c" e "a" + "bc" non danno la
stessa impronta.

`Chiedi` fa tre cose, in ordine:

```csharp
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
```

1. **Risposta registrata.** Se il file esiste (e `Ollama:Risposte` non è
   `vere`), si aspetta `AttesaRegistrate` (predefinito 3 secondi, opzione
   `Ollama:AttesaSecondi`) e si restituisce la risposta salvata. L'attesa serve
   a far vedere che l'AI sta lavorando.
2. **Modello vero.** Altrimenti si chiama Ollama (`stream: false`,
   `keep_alive: "60m"`, `temperature: 0`, `num_ctx: 8192`, `format` = lo
   schema).
3. **Registrazione.** Se il modello ha risposto e `Ollama:Risposte` è
   `registra` o `vere`, la risposta si salva nel file con il record `Registrata`
   (vedi capitolo 3). Con l'impostazione predefinita le domande nuove non si
   salvano: un annuncio incollato da chi prova la demo non finisce su disco.

Regola fondamentale: **se qualcosa va storto si restituisce `null`, non si
lancia un'eccezione**. `Chiedi` cattura `HttpRequestException`,
`TaskCanceledException`, `JsonException`, `KeyNotFoundException`; `ChiediJson`
cattura il JSON non valido. Chi chiama ha sempre un piano B senza AI.

Con `Ollama:Risposte` = `vere` si chiede sempre al modello e si riscrivono i
file: serve a rigenerare le risposte salvate. Il parametro `registra: false` è
per chi ha già un proprio archivio (gli studi clinici di Access): Verify usa
sempre il valore predefinito `true`.

Attenzione: l'impronta cambia se cambia anche un solo carattere della domanda,
delle istruzioni (`IstruzioniLettura`), dello schema (`SchemaLettura`) o un
solo byte dell'immagine. Per questo la pagina, quando può, invia lo screenshot
originale senza ricodificarlo (capitolo 7).

### `Componi`: dal controllo al semaforo

```csharp
var semaforo = controlli.Any(c => c.Esito == "pericolo") ? "rosso"
             : controlli.Any(c => c.Esito == "attenzione") ? "giallo"
             : "verde";
```

| Semaforo | Titolo | Quando |
|---|---|---|
| rosso | Non sicuro · non acquistare | almeno un `pericolo` |
| giallo | Non possiamo confermare · chiedi prima | nessun `pericolo`, almeno un `attenzione` |
| verde | Sito autorizzato | solo `ok` |

Titolo e consiglio si scelgono con una `switch` che restituisce una tupla.
Solo con il rosso si compone `Segnalazione`: l'oggetto (sito o annuncio), la
data e l'elenco dei soli controlli `pericolo`.

### I tre siti simulati, come banco di prova

| Sito | Elenco | Logo | Testo | Risultato |
|---|---|---|---|---|
| `farmacia-del-corso.example` | sì | porta alla sua scheda | prodotti da banco | verde |
| `farmacia-sole.example` | sì | manca | prodotti da banco | giallo |
| `farmaci-rapidi-shop.example` | no | porta alla scheda di Farmacia del Corso | GLP-1, antibiotico, 6 segnali | rosso |
| `altro-sito.example` (non esiste) | no | pagina non leggibile | — | rosso |

## 6. Frontend: struttura HTML

Stesso scheletro di Access (`body.app`, `aside.lato`, `main.contenuto`, CSS
`cursus.css` + `shell.css`, `info.js` in fondo), ma più semplice:

- `cursus.css` è caricato con un parametro di versione (`/cursus.css?v=6`):
  cambiando il numero l'indirizzo cambia e nessun browser usa la copia vecchia;
- il logo è un `svg` dentro `a.logo` (la C di puntini con la croce), animato
  solo via CSS;
- nel menu laterale **non ci sono linguette**: sono link normali verso
  `/access/?parte=…`; la voce attiva ha `aria-current="page"`;
- i due bottoni dell'area (`.ruoli`) cambiano pagina con
  `onclick="location.href='…'"`;
- una sola schermata a due colonne.

| Colonna | Elemento | id |
|---|---|---|
| sinistra | form | `modulo` |
| | area di testo | `testo` |
| | bottone Verifica | `invia` |
| | input file dentro `label.carica` | `immagine` |
| | bottoni di esempio | `data-esempio="…"`, `esempioImmagine` |
| | anteprima dello screenshot (`figure.anteprima`) | `anteprima`, `immagineAnteprima` |
| destra (`.fisso`) | attesa | `attesa`, `testoAttesa` |
| | risultato | `risultato` |
| | semaforo | `semaforo` (con `.icona`), `titolo` |
| | cosa è stato controllato | `oggetto` |
| | elenco dei controlli | `controlli` |
| | consiglio | `consiglio` |
| | bottoni | `apriSito`, `preparaSegnalazione` |
| | segnalazione | `bloccoSegnalazione`, `testoSegnalazione`, `scaricaSegnalazione` |
| | testo dello screenshot | `bloccoLetto`, `testoLetto` |

L'input file è nascosto dentro una `label`: cliccando la label si apre la
scelta del file, e la label si può disegnare come un bottone (`.carica` in
`cursus.css`). Verifica e Carica immagine stanno affiancati in `.riga-invio`.

Le azioni che usano l'AI hanno le **stelline**: un `svg.icona-ai` prima del
testo e la classe `con-ai` sul bottone (o sulla label). Le hanno Verifica,
Carica immagine e Screenshot di esempio.

```html
<button class="primario con-ai" type="submit" id="invia"><svg class="icona-ai" viewBox="0 0 24 24" role="img" aria-label="AI">…</svg>Verifica</button>
```

`aria-label="AI"` fa leggere allo screen reader "AI Verifica".

Il riquadro `.vuoto` sparisce via CSS quando `#risultato` non è più `hidden`
(`#risultato:not([hidden]) + .vuoto`, in `shell.css`).

CSS specifico di Verify, in `cursus.css`: `.semaforo` con le varianti `.rosso`,
`.giallo`, `.verde`; `.oggetto`; `ul.controlli`; `.segno` con `.ok`,
`.attenzione`, `.pericolo`; `.etichetta-ai`; `.esempi`; `.icona-ai` e
`.con-ai`; le animazioni del logo (`c-accende`, `c-onda`, `c-croce`, `c-giro`,
spente con `prefers-reduced-motion`). In `shell.css`: `.anteprima` e
`.riga-invio`.

## 7. Frontend: JavaScript

### Costanti

```javascript
const $ = id => document.getElementById(id);
const ICONE = { rosso: '✕', giallo: '!', verde: '✓' };
const SEGNI = { ok: '✓', attenzione: '!', pericolo: '✕' };
const ETICHETTE = { ok: 'A posto', attenzione: 'Attenzione', pericolo: 'Pericolo' };
const eLink = t => /^(https?:\/\/)?[a-z0-9-]+(\.[a-z0-9-]+)+([/?#]\S*)?$/i.test(t);
```

`eLink` è quasi la stessa regola del backend, ma serve **solo** a scegliere il
messaggio di attesa ("Controllo il sito…" oppure "L'AI sta leggendo
l'annuncio…"). La decisione vera la prende il backend.

### Attesa e chiamata

```javascript
function attesa(messaggio) {
  $('testoAttesa').textContent = messaggio ?? '';
  $('attesa').hidden = !messaggio;
  $('invia').disabled = !!messaggio;
  if (messaggio) $('risultato').hidden = true;
}

async function chiedi(url, corpo, messaggio) {
  attesa(messaggio);
  try {
    const risposta = await fetch(url, {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(corpo)
    });
    const dati = await risposta.json();
    if (!risposta.ok) throw new Error(dati.errore ?? '');
    mostra(dati);
  } catch (e) {
    alert(e.message || 'Non riesco a fare la verifica. Riprova tra poco.');
  } finally {
    attesa(null);
  }
}
```

Una sola funzione `attesa` accende e spegne tutto: con un messaggio mostra la
rotellina e disabilita il bottone, con `null` ripristina. `chiedi` è usata sia
per il testo sia per l'immagine. I messaggi di attesa non promettono una durata:
con una risposta registrata bastano pochi secondi, con il modello vero può
servire di più.

### Verifica di testo o link

```javascript
function verifica() {
  const testo = $('testo').value.trim();
  if (!testo) { $('testo').focus(); return; }
  anteprima(null);
  chiedi('/api/verifica', { testo }, eLink(testo) ? 'Controllo il sito…' : "L'AI sta leggendo l'annuncio…");
}

$('modulo').addEventListener('submit', e => { e.preventDefault(); verifica(); });
document.querySelectorAll('[data-esempio]').forEach(b =>
  b.addEventListener('click', () => { $('testo').value = b.dataset.esempio; verifica(); }));
```

I bottoni di esempio portano il loro testo nell'attributo `data-esempio`: un
solo ciclo li gestisce tutti, e per aggiungerne uno basta scrivere l'HTML.
`anteprima(null)` toglie l'eventuale screenshot di una verifica precedente.

### Anteprima dello screenshot

```javascript
let urlAnteprima = null;
function anteprima(blob) {
  if (urlAnteprima) URL.revokeObjectURL(urlAnteprima);
  urlAnteprima = blob ? URL.createObjectURL(blob) : null;
  if (urlAnteprima) $('immagineAnteprima').src = urlAnteprima;
  else $('immagineAnteprima').removeAttribute('src');
  $('anteprima').hidden = !blob;
}
```

A sinistra si vede quale immagine sta leggendo l'AI. `URL.createObjectURL`
crea un indirizzo temporaneo per il file; `revokeObjectURL` libera quello
precedente.

### Screenshot: originale o rimpicciolito

```javascript
async function verificaImmagine(blob) {
  anteprima(blob);
  const bitmap = await createImageBitmap(blob);
  const scala = Math.min(1, 1100 / Math.max(bitmap.width, bitmap.height));
  const tela = document.createElement('canvas');
  tela.width = Math.round(bitmap.width * scala);
  tela.height = Math.round(bitmap.height * scala);
  tela.getContext('2d').drawImage(bitmap, 0, 0, tela.width, tela.height);
  const originale = scala === 1 && /^image\/(png|jpeg)$/.test(blob.type) && blob.size < 2_000_000;
  const immagineBase64 = originale
    ? await new Promise(fatto => { const f = new FileReader(); f.onload = () => fatto(f.result.split(',')[1]); f.readAsDataURL(blob); })
    : tela.toDataURL('image/jpeg', 0.9).split(',')[1];
  $('testo').value = '';
  chiedi('/api/verifica-immagine', { immagineBase64 }, "L'AI sta leggendo lo screenshot…");
}
```

Passo per passo:

1. `createImageBitmap(blob)` decodifica il file scelto;
2. `scala` porta il lato più lungo a 1100 pixel al massimo (`Math.min(1, …)`
   evita di ingrandire le immagini piccole);
3. si disegna l'immagine ridotta su un `<canvas>` non visibile;
4. si sceglie cosa inviare:

   | Immagine | Cosa parte |
   |---|---|
   | già piccola (`scala === 1`), PNG o JPEG, sotto i 2 MB | il **file originale**, letto con `FileReader.readAsDataURL` |
   | tutte le altre | la tela ricodificata con `toDataURL('image/jpeg', 0.9)` |

5. in entrambi i casi si ottiene `data:image/…;base64,XXXX`: `.split(',')[1]`
   tiene solo `XXXX`, che è ciò che vuole Ollama.

Perché l'originale: ogni browser ricodifica il JPEG in modo un po' diverso, e
un solo byte diverso cambia l'impronta della domanda (capitolo 5). Inviando il
file così com'è, lo screenshot di esempio ritrova la sua risposta registrata in
ogni browser.

Qui l'immagine viaggia come JSON (base64), non come `FormData`: è la
differenza con l'allegato PDF di Access.

```javascript
$('immagine').addEventListener('change', e => {
  if (e.target.files[0]) verificaImmagine(e.target.files[0]);
  e.target.value = '';      // così si può ricaricare lo stesso file
});
$('esempioImmagine').addEventListener('click', async () =>
  verificaImmagine(await (await fetch('/sim/annuncio-social.png')).blob()));
```

L'esempio scarica un'immagine del sito e la tratta come un file caricato:
`fetch(...).blob()` dà lo stesso tipo di oggetto di `input.files[0]`.

### `mostra(r)`: dal `Risultato` alla pagina

| Campo | Dove finisce |
|---|---|
| `semaforo` | classe di `#semaforo` (`'semaforo ' + r.semaforo`) e icona |
| `titolo` | `#titolo` |
| `tipo`, `dominio`, `testoLetto` | frase in `#oggetto` |
| `controlli` | un `<li>` ciascuno in `#controlli` |
| `consiglio` | `#consiglio` |
| `tipo === 'sito'` | mostra `apriSito`, che apre `/sim/<dominio>/` |
| `segnalazione` | mostra `preparaSegnalazione` e riempie `testoSegnalazione` |
| `testoLetto` | mostra `bloccoLetto` |

Per ogni controllo:

```javascript
const segno = document.createElement('span');
segno.className = 'segno ' + c.esito;
segno.textContent = SEGNI[c.esito];
segno.setAttribute('role', 'img');
segno.setAttribute('aria-label', ETICHETTE[c.esito]);   // lo screen reader legge "Pericolo"
const testo = document.createElement('span');
testo.textContent = c.testo;
if (c.fonte === 'ai') { /* aggiunge l'etichetta "letto dall'AI" */ }
```

I valori che arrivano dal backend (`rosso`, `pericolo`, `ai`) sono usati
direttamente come nomi di classe CSS: è il motivo per cui nel backend sono
stringhe semplici in minuscolo.

Come in Access, niente `innerHTML`: i testi entrano solo con `textContent`.

La segnalazione resta nascosta finché l'utente non preme "Prepara la
segnalazione ai NAS":

```javascript
$('preparaSegnalazione').addEventListener('click', () => { $('bloccoSegnalazione').hidden = false; });
```

Sotto il testo c'è il bottone "Scarica documento" (`scaricaSegnalazione`), per
ora **senza azione**: nessun gestore di eventi è collegato, e la pagina non
copia nulla negli appunti.

### Collegamento diretto

```javascript
const iniziale = new URLSearchParams(location.search).get('q');
if (iniziale) { $('testo').value = iniziale; verifica(); }
```

`/?q=farmaci-rapidi-shop.example` apre la pagina e lancia subito la verifica
(il backend non reindirizza `/` quando ci sono parametri).

## 8. La pagina del registro: `wwwroot/registro/index.html`

Pagina indipendente, con lo stile dei siti simulati (`/sim/sim.css`). Scarica
`/api/registro` e crea un riquadro per farmacia. Legge `?dominio=…` dall'URL e
mette in evidenza (classe `evidenza`) la farmacia corrispondente.

È la pagina a cui porta il clic sul logo comune:
`/registro/?dominio=farmacia-del-corso.example`. Il backend legge lo stesso
parametro nell'`href` del logo per capire a chi appartiene.

## 9. Validazione, sicurezza ed errori

Backend:

- testo o immagine vuoti → 400 con `{ errore }`;
- il dominio passa sempre dalla regex prima di diventare un percorso di file;
- il backend **non scarica mai** un sito vero: legge solo i file in `wwwroot/sim/`;
- le citazioni dell'AI sono accettate solo se presenti nel testo;
- se Ollama non risponde e non c'è una risposta registrata, `ChiediJson`
  restituisce `null` e l'annuncio viene valutato con le sole regole;
- il nome dei file in `Data/risposte-ai/` è un'impronta esadecimale calcolata
  dal server, mai un testo scelto dall'utente.

Frontend:

- testo vuoto → il cursore torna nell'area di testo, nessuna chiamata;
- `encodeURIComponent(r.dominio)` quando il dominio entra in un URL;
- un solo `try/catch/finally` in `chiedi`: errore → `alert`, e in ogni caso
  l'attesa si spegne.

| Status | Quando |
|---|---|
| 400 | testo o immagine mancanti |
| 503 | l'AI non è riuscita a leggere l'immagine (Ollama spento e nessuna risposta registrata) |

Cosa resta salvato: la pagina non usa `localStorage` né `sessionStorage`.
Nemmeno il server salva le domande di chi usa la pagina: con l'impostazione
predefinita una risposta nuova del modello non si scrive su disco. Solo con
`Ollama:Risposte` = `registra` o `vere` finisce in `Data/risposte-ai/`, insieme
all'inizio della domanda (per un annuncio, i primi 200 caratteri): è il modo
con cui si preparano gli esempi della demo.

## 10. Ordine consigliato per ricostruirlo

### Backend

1. `registro.json` e `regole.json` con i loro record;
2. `Componi`: dalla lista di controlli al semaforo (si prova subito, senza altro);
3. `ControllaTesto`;
4. `VerificaSito`: elenco → pagina simulata → logo → testo;
5. `Verifica` con la regex dell'indirizzo; endpoint `/api/verifica` e `/api/registro`;
6. i tre siti simulati e la pagina `/registro/`, per provare i tre colori;
7. `VerificaAnnuncio` senza AI, poi con `ChiediJson` e i cinque filtri;
8. `Ollama.LeggiImmagine`, `VerificaImmagine`, endpoint `/api/verifica-immagine`;
9. le risposte registrate in `Ollama.Chiedi`: `Impronta`, lettura con
   `AttesaRegistrate`, scrittura in `Data/risposte-ai/`;
10. avvio: `ContentRootPath` per la versione pronta, `UseStaticFiles` con
    `no-cache`, porta in `appsettings.json`, zip con `pubblica.ps1`.

### Frontend

1. scheletro: `aside.lato` con i link, form a sinistra, `#risultato` a destra;
2. `attesa` e `chiedi`;
3. `verifica` e il `submit` del form;
4. `mostra` con semaforo, controlli e consiglio;
5. bottoni `data-esempio`;
6. segnalazione (`preparaSegnalazione`, `bloccoSegnalazione`);
7. screenshot: `anteprima`, `verificaImmagine` con la scelta originale/JPEG,
   input file, esempio;
8. stelline AI (`svg.icona-ai`, classe `con-ai`);
9. parametro `?q=`.

## 11. Schema mentale

```text
input ──> è un indirizzo? ──sì──> VerificaSito      (regole)      ─┐
              │                                                     ├─> lista di Controllo ─> Componi ─> semaforo
              no ──────────────> VerificaAnnuncio  (regole + AI) ─┘
immagine ──> AI trascrive ──────────┘

ogni domanda all'AI ──> impronta ──> c'è in Data/risposte-ai/? ──sì──> attesa, poi risposta salvata
                                                  └──no──> modello vero (salvata solo con "registra")
```

Tre regole da non rompere quando si modifica:

1. ogni verifica aggiunge un `Controllo`; il colore lo decide solo `Componi`;
2. il `pericolo` nasce da fatti (elenco, logo, farmaco con ricetta), mai dalla sola AI;
3. ciò che dice l'AI deve citare parole presenti nel testo, e la spiegazione è scritta a mano.
