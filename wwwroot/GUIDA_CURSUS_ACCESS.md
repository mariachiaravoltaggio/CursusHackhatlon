# Cursus: guida completa a Cursus Access

Questa guida descrive come sono costruiti il frontend e il backend della pagina
`wwwroot/access/index.html`. È una guida didattica basata sul codice reale del
progetto: serve a ricostruire la pagina da sola, non sostituisce i file
originali né introduce nuove funzionalità.

Come usarla: leggi le sezioni 1-3 per avere la mappa, poi segui l'ordine della
sezione 22 tenendo aperto il file sorgente indicato in ogni capitolo. Per
installare e provare l'app vale il `README.md`.

## 1. Architettura generale

Il progetto è un'applicazione ASP.NET Core Minimal API (.NET 10) con:

- backend in C# nella radice del progetto (un file per classe, nessuna cartella);
- dati JSON e testi nella cartella `Data/`;
- frontend statico nella cartella `wwwroot/`;
- chiamate HTTP dal browser alle API con `fetch`;
- modello AI locale (Ollama) per estrazioni e riscritture, con le risposte
  registrate su disco così la demo funziona anche senza Ollama;
- due fonti esterne lette dal server: ClinicalTrials.gov (studi clinici) e le
  pagine pubbliche della Gazzetta Ufficiale (avvisi AIFA);
- salvataggi persistenti su file in `Data/`;
- piccoli salvataggi nel browser con `localStorage` e `sessionStorage`.

Nella stessa applicazione convivono due prodotti:

- **Cursus Verify** (`wwwroot/index.html`, `Verificatore.cs`, API `/api/verifica…`);
- **Cursus Access** (`wwwroot/access/index.html`, `Access.cs`, `Studi.cs`,
  `Riuso.cs`, `Gazzetta.cs`, API `/api/access/…`), oggetto di questa guida.

L'indirizzo `/` senza parametri porta sempre a `/access/`.

Flusso principale:

```text
Browser
  -> /access/index.html  (HTML + un unico <script> inline)
     CSS in due file esterni: /cursus.css e /shell.css
     più /info.js (i popup "A cosa serve")
  -> fetch("/api/access/...")
  -> endpoint Minimal API in Program.cs
  -> classe C# dedicata (Access, Studi, Riuso, Gazzetta)
  -> Ollama locale (o la sua risposta registrata in Data/risposte-ai/),
     ClinicalTrials.gov, Gazzetta Ufficiale oppure Data/*
  -> risposta JSON (o testo semplice)
  -> il JavaScript costruisce il DOM
```

## 2. Struttura delle cartelle

```text
Cursus/
├── Program.cs                  avvio, servizi, tutti gli endpoint
├── Access.cs                   classe Access + record di determina, percorsi, caso reale
├── Studi.cs                    classe Studi + record di malattie, pazienti, studi
├── Riuso.cs                    classe Riuso + record di anagrafica e bozza
├── Gazzetta.cs                 classe Gazzetta: avvisi AIFA in Gazzetta Ufficiale
├── Ollama.cs                   collegamento al modello AI locale e risposte registrate
├── Verificatore.cs             Cursus Verify (serve per compilare Program.cs)
├── CursusVerify.csproj         net10.0, pacchetto PdfPig 0.1.16, copia di Data/ nella pubblicazione
├── appsettings.json            livelli di log e porta ("Urls")
├── appsettings.Development.json
├── Properties/launchSettings.json   http://localhost:5219
├── pubblica.ps1                crea gli zip pronti da avviare
├── pubblicazione/              creata da pubblica.ps1 (esclusa da git)
├── Data/
│   ├── malattie.json           caricato all'avvio
│   ├── pazienti.json           caricato all'avvio
│   ├── registro.json, regole.json   caricati all'avvio (servono a Verify)
│   ├── percorsi.json           letto a ogni richiesta
│   ├── caso-reale.json         letto a ogni richiesta
│   ├── anagrafiche.json        letto a ogni richiesta
│   ├── pubblicati.json         scritto dal backend (può non esistere)
│   ├── atto-modello.txt        la nota della Lombardia, usata da Riuso.DaAtto
│   ├── determine/              una determina per cura: tirzepatide.txt, zanidatamab.txt
│   ├── risposte-ai/            scritta dal backend: risposte del modello registrate
│   └── cache-studi/            scritta dal backend: studi, spiegazioni, confronti
├── wwwroot/
│   ├── access/index.html       la pagina di questa guida
│   ├── cursus.css              stile comune a Verify e Access (con il logo animato)
│   ├── shell.css               impaginazione "ad applicazione" e componenti di Access
│   ├── info.js                 trasforma i riquadri "A cosa serve" in popup
│   ├── italia.json             contorni delle Regioni per la cartina
│   ├── favicon.svg
│   ├── index.html, registro/, sim/   Cursus Verify
├── README.md
├── GUIDA_CURSUS_ACCESS.md
└── GUIDA_CURSUS_VERIFY.md
```

Regola utile: i dati modificabili stanno in `Data/`, ciò che il browser scarica
sta in `wwwroot/`.

Le cartelle `Data/risposte-ai/` e `Data/cache-studi/` non si scrivono a mano:
le riempie l'app mentre lavora (sezioni 5.1 e 5.3).

Attenzione: `Program.cs` all'avvio carica anche `registro.json` e
`regole.json` e registra `Verificatore`. Se ricostruisci **solo** Access,
togli quelle righe (e gli endpoint `/api/registro`, `/api/verifica`,
`/api/verifica-immagine`), altrimenti l'app non parte senza quei file.

## 3. Backend: `Program.cs` dall'alto in basso

L'ordine conta: prima si sceglie la cartella dei contenuti e si configurano i
servizi sul `builder`, poi si chiama `builder.Build()`, poi si registrano
middleware ed endpoint, infine `app.Run()`.

```csharp
using System.Text.Json;
using CursusVerify;

// 0. Dove stanno Data/ e wwwroot/
static bool HaIDati(string cartella) => File.Exists(Path.Combine(cartella, "Data", "registro.json"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = !HaIDati(Directory.GetCurrentDirectory()) && HaIDati(AppContext.BaseDirectory) ? AppContext.BaseDirectory : null
});

// 1. Lettura dei file di dati
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var cartellaDati = Path.Combine(builder.Environment.ContentRootPath, "Data");
T Carica<T>(string file) => JsonSerializer.Deserialize<T>(
    File.ReadAllText(Path.Combine(cartellaDati, file)), json)!;

// 2. Servizi (PRIMA di Build)
builder.Services.AddHttpClient<Ollama>(c =>
{
    c.BaseAddress = new Uri(builder.Configuration["Ollama:Url"] ?? "http://localhost:11434/");
    c.Timeout = TimeSpan.FromMinutes(4);
});
builder.Services.AddTransient<Access>();
builder.Services.AddTransient<Riuso>();
builder.Services.AddHttpClient<Studi>(c => c.DefaultRequestHeaders.UserAgent.ParseAdd("CursusDemo/1.0"));
builder.Services.AddHttpClient<Gazzetta>(c =>
{
    c.BaseAddress = new Uri("https://www.gazzettaufficiale.it/");
    c.DefaultRequestHeaders.UserAgent.ParseAdd("CursusDemo/1.0");
    c.Timeout = TimeSpan.FromMinutes(3);
});
var malattie = Carica<List<Malattia>>("malattie.json");

// 3. Applicazione
var app = builder.Build();
app.Use(async (ctx, next) =>            // "/" senza parametri -> Cursus Access
{
    if (ctx.Request.Path == "/" && !ctx.Request.QueryString.HasValue)
    {
        ctx.Response.Redirect("/access/");
        return;
    }
    await next();
});
app.UseDefaultFiles();   // "/access/" -> "/access/index.html"
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache"
});

// 4. Endpoint: app.MapGet / MapPost ...

app.Run();
```

Concetti:

- `ContentRootPath`: è la cartella da cui si leggono `Data/` e `wwwroot/`. Vale
  prima la cartella da cui si avvia l'app, se contiene i dati: con `dotnet run`
  è la cartella del progetto, con il doppio clic sulla versione pronta è quella
  dell'eseguibile. Solo se lì i dati non ci sono (versione pronta avviata da
  un'altra cartella) si usa la cartella dell'eseguibile. Non basta che accanto
  all'eseguibile esista una cartella `Data`: in `bin/` può restarne una vecchia
  da compilazioni precedenti, e l'app leggerebbe dati superati.
- `JsonSerializerDefaults.Web`: i nomi JSON sono in camelCase e il confronto
  non distingue maiuscole/minuscole. Il record C# `Paziente(string Chiave, …)`
  diventa `{ "chiave": … }`. Le stesse opzioni valgono in automatico per ciò
  che gli endpoint restituiscono, quindi il frontend legge sempre camelCase
  (`s.dati.principioAttivo`, `p.primaDellaGazzetta`).
- `AddHttpClient<T>` registra la classe `T` e le passa nel costruttore un
  `HttpClient` già configurato ("typed client"). `Gazzetta` ha già l'indirizzo
  di base: nei suoi metodi bastano percorsi relativi.
- `AddTransient<T>` crea una nuova istanza a ogni richiesta. Le cache che devono
  sopravvivere tra una richiesta e l'altra sono quindi campi `static`.
- `Cache-Control: no-cache`: il browser ricontrolla ogni volta pagine, CSS e
  script; con l'ETag non li riscarica se non sono cambiati.
- Negli endpoint i servizi si chiedono come parametri della lambda: ASP.NET li
  inietta da solo, insieme a `CancellationToken ct`.
- La porta è in `appsettings.json`: `"Urls": "http://localhost:5219"`. Non c'è
  la sezione `Ollama`: valgono i valori predefiniti scritti nel codice. Per
  cambiarli si aggiunge:

```json
"Ollama": {
  "Url": "http://localhost:11434/",
  "ModelloTesto": "qwen3-vl:4b-instruct",
  "ModelloImmagini": "qwen3-vl:4b-instruct",
  "Risposte": "registrate",
  "AttesaSecondi": 1
}
```

Cosa viene letto quando:

| Quando | File |
|---|---|
| Una volta all'avvio | `malattie.json`, `pazienti.json` (+ `registro.json`, `regole.json` per Verify) |
| A ogni richiesta | `percorsi.json`, `caso-reale.json`, `anagrafiche.json`, `pubblicati.json`, `determine/<cura>.txt`, `atto-modello.txt` |
| A ogni domanda all'AI | `risposte-ai/<impronta>.json` (se esiste) |
| A ogni studio da spiegare o confrontare | `cache-studi/…` |

I file letti a ogni richiesta si possono correggere senza riavviare l'app.

## 4. I dati in `Data/`

Ogni file corrisponde a un record C#. I nomi qui sotto sono quelli JSON.

`malattie.json` → `List<Malattia>` (in `Studi.cs`)

```json
{ "chiave": "asma-severo", "nome": "Asma severo", "inglese": "severe asthma" }
```

`inglese` è il testo cercato su ClinicalTrials.gov.

`pazienti.json` → `List<Paziente>` (cartelle inventate: `luca`, `anna`)

```json
{ "chiave": "luca", "nome": "Luca M.", "eta": 46, "sesso": "M", "regione": "Lazio",
  "malattie": ["asma-severo"], "cartella": ["riga 1", "riga 2"] }
```

`percorsi.json` → `List<Percorso>`: le cure in percorso, tutte reali.

```json
{ "chiave": "...", "nomeCommerciale": "...", "principioAttivo": "...", "malattia": "asma-severo",
  "indicazione": "...", "stato": "...", "azione": "...", "perIlPaziente": "...",
  "urgente": true, "prossima": "...",
  "tappe": [ { "data": "2025-12-11", "evento": "...", "fase": "Europa", "fonte": "EMA", "url": "..." } ],
  "anticipazione": { "indicazioneTesto": "...", "classe": "A", "pht": true, "regime": "...",
                     "piano": true, "registro": false, "innovativo": false, "nota": null,
                     "prescrittori": "...", "dataCda": "18 novembre 2026", "daConfermare": ["..."],
                     "fonteEsito": "...", "urlEsito": "..." },
  "inGazzetta": { "numeroGazzetta": 269, "dataGazzetta": "2026-11-18",
                  "determina": "DET PRES 1590/2026", "dataDetermina": "2026-11-11",
                  "url": "...", "soloAvviso": true },
  "nessunAtto": [ { "regione": "Lazio", "verificatoIl": "2026-11-30", "fonte": "...", "url": "..." } ] }
```

Ogni cura ha `anticipazione` **oppure** `inGazzetta`, mai tutte e due:

- `anticipazione`: il rimborso è approvato ma non ancora pubblicato. I dati
  vengono dall'esito del consiglio di amministrazione di AIFA;
- `inGazzetta`: la cura è già pubblicata. `soloAvviso: true` vuol dire che in
  Gazzetta è uscito solo l'avviso AIFA e la determina sta sul portale
  TrovaNormeFarmaco (succede dal 2025);
- `nomeCommerciale`: serve a riconoscere la cura negli avvisi in Gazzetta;
- `nessunAtto`: verifiche fatte a mano: in quella Regione, a quella data, non
  risulta nessun atto sulla cura.

Le quattro cure dell'esempio:

| Cura | Malattia | Nel file | Situazione |
|---|---|---|---|
| `depemokimab` | `asma-severo` | `anticipazione` | prima della Gazzetta |
| `elinzanetant` | `tumore-seno` | `anticipazione` | prima della Gazzetta |
| `zanidatamab` | `tumore-vie-biliari` | `inGazzetta` (solo avviso), `nessunAtto` per il Lazio | in Gazzetta, nessun atto regionale |
| `tirzepatide` | `diabete-tipo-2` | non è in `percorsi.json`: la costruisce `/api/access/percorsi` da `caso-reale.json` | in Gazzetta, atti di 8 Regioni |

`caso-reale.json` → `CasoReale`: la tirzepatide, già in Gazzetta.

```json
{ "titolo": "...", "principioAttivo": "tirzepatide", "gazzetta": "2025-02-22",
  "nota": "...", "notaRegioni": "...",
  "tappe":   [ { "data": "...", "evento": "...", "fonte": "...", "url": "...", "fase": "...", "access": true } ],
  "regioni": [ { "regione": "Lazio", "atto": "...", "tipo": "...", "data": "...", "url": "...",
                 "fatti": ["prescrittori", "canale"], "avviso": "...", "urlAvviso": "..." } ] }
```

La tappa con `access: true` è quella in cui "parte Cursus" (delibera AIFA).
`fatti` elenca i passi del pacchetto (le chiavi di `AzioneRegione`, sezione
5.2) che quell'atto ha già coperto: nel Lazio la circolare ha già detto chi
prescrive e quale canale si usa.

`determine/<cura>.txt`: il testo della determina pubblicata, uno per cura
(`tirzepatide.txt`, `zanidatamab.txt`). Le prime righe dicono da dove viene
l'atto e avvertono che il nome commerciale e l'azienda sono stati sostituiti.
Le cure prima della Gazzetta non hanno il file.

`atto-modello.txt`: la nota della Lombardia sulla tirzepatide, punto di
partenza di `Riuso.DaAtto`.

`anagrafiche.json` → `Dictionary<string, Anagrafica>`, chiave = nome della
Regione (`Lombardia`, `Basilicata`, `Lazio`).

```json
{ "Lazio": { "ufficio": "...", "destinatari": "...", "farmacie": "...",
             "acquisti": "...", "sistema": "...", "firma": "...", "origine": "..." } }
```

`pubblicati.json` → `List<Pubblicazione>`, scritto da `/api/access/pubblica`.

`risposte-ai/` e `cache-studi/`: archivi scritti dall'app. Il primo contiene
una risposta del modello per ogni domanda già fatta (sezione 5.1); il secondo
le ricerche su ClinicalTrials.gov e le spiegazioni e i confronti degli studi
(sezione 5.3).

`italia.json` (in `wwwroot/`, lo scarica il browser):

```json
{ "fonte": "...", "lon0": 6.5, "lat0": 47.2, "kx": 32.69, "ky": 44,
  "riquadro": [0, 0, 397, 469],
  "regioni": [ { "nome": "Piemonte", "anelli": [[x1, y1, x2, y2, ...]] } ] }
```

Le coordinate degli anelli sono già proiettate in pixel: un punto
geografico si converte con `x = (lon - lon0) * kx`, `y = (lat0 - lat) * ky`.

## 5. Le classi del backend

Tutte usano il "costruttore primario" di C#: `public class Access(Ollama ollama)`
dichiara insieme la classe e le sue dipendenze.

### 5.1 `Ollama.cs`

Collegamento al modello locale.

```csharp
public class Ollama(HttpClient http, IConfiguration config, IWebHostEnvironment ambiente, ILogger<Ollama> log)
```

| Membro | Uso |
|---|---|
| `ChiediJson<T>(sistema, utente, schemaJson, ct, registra = true)` | risposta JSON conforme a uno schema, deserializzata in `T` |
| `LeggiImmagine(base64, ct)` | trascrive il testo di un'immagine (usato da Verify) |
| `ModelloTesto`, `ModelloImmagini` | da `Ollama:ModelloTesto` / `Ollama:ModelloImmagini`, predefinito `qwen3-vl:4b-instruct` |
| `AttesaRegistrate` | da `Ollama:AttesaSecondi`, predefinito 1 secondo |
| `Chiedi(...)` (privato) | la chiamata vera, con le risposte registrate |
| `Impronta(...)` (privato) | il nome del file della risposta registrata |

La richiesta a `POST api/chat` di Ollama:

```csharp
var richiesta = new JsonObject
{
    ["model"] = modello,
    ["stream"] = false,                       // una sola risposta, non a pezzi
    ["keep_alive"] = "60m",                   // il modello resta in memoria
    ["options"] = new JsonObject { ["temperature"] = 0, ["num_ctx"] = 8192 },
    ["messages"] = new JsonArray(
        new JsonObject { ["role"] = "system", ["content"] = sistema },
        messaggioUtente)
};
if (formato is not null) richiesta["format"] = formato.DeepClone();   // lo schema JSON
```

La risposta si legge da `message.content`.

**Risposte registrate.** Ogni domanda ha un'impronta: SHA-256 di istruzioni,
testo, immagine e schema, tenuta ai primi 32 caratteri esadecimali.

```csharp
var testo = string.Join("\u001F", sistema, utente, immagine ?? "", formato?.ToJsonString() ?? "");
return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(testo)))[..32].ToLowerInvariant();
```

All'inizio di `Chiedi` si guarda se quella domanda ha già una risposta:

```csharp
var file = Path.Combine(Cartella, Impronta(sistema, utente, immagine, formato) + ".json");
if (registra && UsaSalvate && File.Exists(file))
{
    var salvata = JsonSerializer.Deserialize<Registrata>(await File.ReadAllTextAsync(file, ct), Web);
    if (salvata is not null)
    {
        await Task.Delay(AttesaRegistrate, ct);   // il tempo di vedere che l'AI lavora
        return salvata.Risposta;
    }
}
```

Se non c'è, si chiama il modello. Solo se l'impostazione lo chiede (`SalvaNuove`), si salva un record
`Registrata(Modello, Quando, Domanda, Risposta)` (di `Domanda` si tengono solo
i primi 200 caratteri, per riconoscerla a occhio). `Cartella` è
`Data/risposte-ai/`, creata se manca.

| Impostazione | Effetto |
|---|---|
| `Ollama:Risposte` assente o `registrate` | si riusa la risposta salvata; le domande nuove vanno al modello e non si salvano |
| `Ollama:Risposte` = `registra` | come sopra, ma le risposte nuove si salvano: serve a preparare gli esempi della demo |
| `Ollama:Risposte` = `vere` | si chiede sempre al modello e si riscrive il file |
| `registra: false` | niente archivio: lo usa `Studi`, che ha la sua cache per codice NCT |

Regola fondamentale: **se qualcosa va storto si restituisce `null`, non si
lancia un'eccezione**. `Chiedi` cattura `HttpRequestException`,
`TaskCanceledException`, `JsonException`, `KeyNotFoundException`; `ChiediJson`
cattura il JSON non valido. Chi chiama deve sempre avere un piano B senza AI.

### 5.2 `Access.cs`

Contiene i record (sezione 4 e qui sotto) e la classe `Access`, che dalla
determina produce la `Scheda`, cioè il "pacchetto".

```csharp
public record Lettura(
    string Farmaco, string PrincipioAttivo, string Indicazione, string ClasseRimborso,
    string RegimeFornitura, string ChiPrescrive, List<string> Criteri, string InParoleSemplici);

public record Scheda(
    Lettura Dati,
    bool RegistroAifa, bool PianoTerapeutico, string? DurataPiano, bool Innovativo,
    string? NotaAifa, bool Pht,
    List<string> DaPreparare,     // per il paziente, insieme al medico
    string BozzaProntuario,        // testo pronto da portare in commissione
    string Fonte,                  // "ai" | "regole"
    List<string>? DaConfermare = null,
    bool Anticipato = false,
    List<AzioneRegione>? Azioni = null);

public record AzioneRegione(string Chiave, string Titolo, string Spiegazione, string Tipo, string? Vai = null);
```

`Tipo` vale `documento` (Cursus lo prepara), `decisione` (la prende la
Regione) o `esterno` (si fa altrove). `Vai` dice a quale tappa del pacchetto
appartiene il passo: `dati`, `scheda`, `nota`, `pazienti`; senza `Vai` il
passo si fa fuori da Cursus.

Gli altri record del file: `RichiestaDetermina(Testo)`, `Pubblicazione`,
`TestoSemplice`, `Anticipazione`, `Tappa`, `AttoRegione` (con `Fatti`),
`CasoReale`, `TappaPercorso`, `Percorso`, `InGazzetta`, `NessunAtto`.

```csharp
public record Percorso(string Chiave, string PrincipioAttivo, string Indicazione, string Stato, string Azione,
    bool Urgente, string? Prossima, List<TappaPercorso> Tappe, string? Malattia = null, string? PerIlPaziente = null,
    Anticipazione? Anticipazione = null,
    string? NomeCommerciale = null, InGazzetta? InGazzetta = null, List<NessunAtto>? NessunAtto = null);

public record InGazzetta(int NumeroGazzetta, DateOnly DataGazzetta, string Determina, DateOnly DataDetermina,
    string Url, bool SoloAvviso);
public record NessunAtto(string Regione, DateOnly VerificatoIl, string Fonte, string Url);
```

La classe è `partial` perché usa `[GeneratedRegex]`: ogni espressione regolare
è un metodo `private static partial Regex RxNome();`.

Metodi:

| Metodo | Cosa fa |
|---|---|
| `Analizza(testo, ct)` | pubblico. Guarda nella cache `GiaLette`; altrimenti chiama `Leggi` e salva il risultato **solo se** `Fonte == "ai"` |
| `Leggi(testo, ct)` | chiede a Ollama la `Lettura`, la completa con le regole, ricava gli obblighi dal testo, ripulisce il testo dell'AI, chiama `Componi` |
| `Anticipa(percorso, ct)` | pubblico. Pacchetto prima della Gazzetta: i dati vengono da `percorso.Anticipazione`, l'AI scrive solo le quattro frasi per il paziente. Cache `Anticipate` per chiave della cura |
| `Componi(...)` | deterministico: costruisce `DaPreparare`, `Azioni` e la bozza per il prontuario |
| `Riduci(testo)` | se il testo supera 6000 caratteri manda al modello solo titolo + dispositivo (dal punto "Determina:") |
| `Completa(ai, testo)` | per ogni campo: se l'AI non l'ha trovato (vuoto o "non indicato") prova con la regex, altrimenti "non indicato" |
| `ScriviBozza(...)` | testo fisso della scheda per il prontuario, composto con `StringBuilder` |

Il punto più importante, in `Leggi`: **gli obblighi non si chiedono all'AI**.

```csharp
// 1. Si tolgono le frasi che negano ("non è soggetto a piano terapeutico")
var t = RxNegazioni().Replace(testo.ToLowerInvariant(), " ");
// 2. Si cercano le parole nel testo rimasto
var registro   = t.Contains("registro di monitoraggio") || t.Contains("registro aifa");
var piano      = t.Contains("piano terapeutico");
var innovativo = t.Contains("innovativ");
var limitativa = t.Contains("limitativa") || t.Contains("centri ospedalieri") || t.Contains("specialist");
var nota       = RxNota().Match(testo) is { Success: true } n ? n.Groups[1].Value : null;
var pht        = testo.Contains("PHT") || t.Contains("prontuario della distribuzione diretta");
```

Poi si controlla l'AI: dal testo `InParoleSemplici` si eliminano le frasi che
citano un obbligo assente (registro, piano terapeutico, innovatività) e i
`Criteri` si svuotano se la determina non contiene "criteri di eleggibilità".

**Classe e regime: le regole vincono sull'AI.** Nella determina questi due
dati hanno una forma fissa, quindi in `Completa` si prova prima la regola e
solo se non trova nulla si passa alla risposta dell'AI:

```csharp
string Fissa(Regex rx, string? daAi, Regex riserva) =>
    rx.Match(testo) is { Success: true } m ? RxSpazi().Replace(m.Groups[1].Value, " ").Trim() : Scegli(daAi, riserva);

Fissa(RxClasseFissa(), ai?.ClasseRimborso, RxClasse());
Fissa(RxRegimeFisso(), ai?.RegimeFornitura, RxRegime());
```

- `RxClasseFissa` cerca "classe di rimborsabilità" seguita da `A`, `H` o `C`
  (vale la prima confezione elencata);
- `RxRegimeFisso` cerca l'articolo "classificazione ai fini della fornitura
  del medicinale … seguente:" e prende il testo fino alla sigla tra parentesi
  (per esempio `(RR)`);
- `RxPrincipio` riconosce sia "principio attivo: …" sia "a base di …".

**I passi della Regione** (`Azioni`), nell'ordine in cui li crea `Componi`:

| Chiave | Titolo | Tipo | Vai | Quando c'è |
|---|---|---|---|---|
| `dati` | Controllare i dati del farmaco | documento | `dati` | sempre |
| `prontuario` | Aggiornare il prontuario regionale | documento | `scheda` | sempre |
| `innovativo` | Renderlo disponibile subito | decisione | `nota` | farmaco innovativo |
| `prescrittori` | Dire a medici e farmacie chi può prescrivere e come (con Nota AIFA o ricetta normale, documento) oppure Scegliere i centri che possono prescrivere (ricetta limitativa, decisione) | | `nota` | sempre |
| `canale` | Decidere come il farmaco arriva al paziente | decisione | `nota` | PHT |
| `piano` | Dire ai centri come compilare il piano terapeutico | decisione | `nota` | piano terapeutico |
| `pazienti` | Pubblicare la spiegazione per i pazienti | documento | `pazienti` | sempre |
| `registro` | Abilitare i centri al registro di AIFA | esterno | — | registro AIFA |
| `acquisto` | Avviare l'acquisto | esterno | — | sempre |

Con un pacchetto anticipato `Componi` aggiunge in testa a `DaPreparare` la
frase sul rimborso non ancora attivo, e in testa alla bozza la riga
`ANTICIPATA · …`.

Le due cache sono `static ConcurrentDictionary`: vivono finché l'app è accesa.

### 5.3 `Studi.cs`

```csharp
public class Studi(HttpClient http, Ollama ollama, IWebHostEnvironment ambiente, ILogger<Studi> log)
```

Record principali:

```csharp
public record Centro(string Citta, string Struttura, double? Lat = null, double? Lon = null, string? Provincia = null);
public record Studio(string Nct, string TitoloOriginale, bool ConTrattamento, string? Fase,
    string? EtaMinima, string? EtaMassima, string Sesso, List<Centro> Centri, string Url);
public record RicercaStudi(string Malattia, string Fonte, DateTime Aggiornato, List<Studio> Studi);
public record Spiegazione(string Titolo, string CosaStudia, List<string> PerChi, string CosaComporta);
public record RequisitoAi(string Requisito, string? DatoInCartella);      // come risponde l'AI
public record ConfrontoAi(List<RequisitoAi> Requisiti);
public record RequisitoConfrontato(string Requisito, string? InCartella);  // dopo il controllo
public record Confronto(List<RequisitoConfrontato> Requisiti);
```

`Cerca(malattia, ct)`:

1. costruisce l'URL
   `https://clinicaltrials.gov/api/v2/studies?pageSize=40&filter.overallStatus=RECRUITING&query.locn=Italy&query.cond=<inglese>`;
2. scarica con un limite di 20 secondi (`CancellationTokenSource.CreateLinkedTokenSource` + `CancelAfter`);
3. controlla che sia JSON valido e lo salva in `Data/cache-studi/<chiave>.json`;
4. se la rete non risponde usa il file già salvato (`fonte = "copia salvata"`),
   se non c'è restituisce `null` → l'endpoint risponde 503;
5. rilegge il file e per ogni studio tiene solo i centri con
   `country == "Italy"` e stato assente o `RECRUITING`; gli studi senza centri
   italiani si scartano;
6. traduce età ("18 Years" → "18 anni"), sesso e fase;
7. ordina mettendo prima gli studi con trattamento.

`Spiega`, `Confronta` e `PerIlMedico` **non interrogano il registro**: cercano
lo studio nel file `cache-studi/<chiave>.json`. Quindi funzionano solo dopo una
ricerca per quella malattia.

- `Spiega`: se esiste già `spiega-<NCT>.json` aspetta `ollama.AttesaRegistrate`
  e lo restituisce. Altrimenti manda all'AI titolo, riassunto (max 1800
  caratteri) e criteri (max 2600) con `registra: false`, e salva il risultato.
- `Confronta`: stesso schema con `confronta-<NCT>-<paziente>.json`. Prepara le
  righe della cartella (età, sesso, Regione + le righe di `paziente.Cartella`)
  e chiede all'AI i 6 requisiti più importanti, ognuno con la riga della
  cartella che lo riguarda **copiata esattamente**. Poi verifica: il dato vale
  solo se coincide davvero con una riga della cartella, altrimenti
  `InCartella = null`. Nessun giudizio "corrisponde / non corrisponde".
- `PerIlMedico`: restituisce un oggetto anonimo con i dati del registro così
  come sono (titolo ufficiale, disegno, bracci, esiti, criteri, centri), senza
  AI. Del promotore mostra solo la categoria.

L'attesa è la stessa delle risposte registrate di `Ollama`: per chi guarda,
una risposta già pronta si comporta sempre allo stesso modo.

Il controllo su età, sesso e Regione **non è qui**: lo fa il frontend
(funzione `valuta`, sezione 12).

In fondo al file ci sono gli aiuti per navigare un `JsonElement` senza
eccezioni: `Nodo(e, "a", "b")`, `Testo(...)`, `Stringa(...)`, `Numero(...)`,
più `Eta(...)` per tradurre le età.

### 5.4 `Riuso.cs`

Produce la nota regionale.

```csharp
public record Anagrafica(string? Ufficio, string? Destinatari, string? Farmacie,
    string? Acquisti, string? Sistema, string? Firma, string? Origine = null);
public record RichiestaBozza(string? Regione, string? Origine, Anagrafica? Anagrafica,
    string? Determina, string? Cura = null);
public record RichiestaAnticipo(string? Cura);   // usata da /api/access/anticipa
public record Bozza(string Regione, string Origine, string Testo, List<string> DaDecidere,
    int CampiAnagrafica, List<string> Schema, List<string> InAttesa);

public partial class Riuso(IWebHostEnvironment ambiente)
```

L'idea: nel testo le parti da completare sono **segnaposto tra parentesi
quadre**, definiti come costanti (`SUfficio = "[direzione e ufficio competenti]"`,
`SDestinatari`, `SFarmacie`, `SAcquisti`, `SSistema`, `SFirma`, `SCanale`,
`SCentri`). `SchemaStandard` è l'elenco pubblico delle otto parti della nota.

- `DaSchema(regione, scheda, determina, anagrafica, anticipata)`: scrive la nota
  da zero con `StringBuilder`, usando i dati della `Scheda`. Numero della
  determina ed estremi della Gazzetta si ricavano dal testo con due regex; se
  `anticipata` è `true` al loro posto ci sono segnaposto che contengono
  "si completa alla pubblicazione". La riga sulla distribuzione dipende dalla
  scheda:

```csharp
sb.AppendLine(scheda.Pht ? $"- canale distributivo: {SCanale};"
    : d.RegimeFornitura.Contains("OSP") ? "- distribuzione: tramite le farmacie ospedaliere dei centri autorizzati (uso esclusivamente ospedaliero);"
    : "- distribuzione: nelle farmacie convenzionate, con ricetta del Servizio sanitario;");
```

  Solo per i farmaci in PHT il canale è una decisione della Regione; negli
  altri casi lo fissa la determina.
- `DaAtto(regione, anagrafica)`: legge `atto-modello.txt` (proprietà privata
  `Modello`) e con la tabella `Locali` (coppie "regex da trovare → testo da
  mettere") sostituisce le parti proprie della Lombardia con i segnaposto. Ciò
  che sfugge (`Lombardia`, `ATS`, `ASST`…) diventa `[da adattare]`.
- `Chiudi(...)`: comune ai due. Sostituisce i sei segnaposto dell'anagrafica con
  i valori ricevuti e **conta quanti ne ha compilati** (`CampiAnagrafica`). Poi
  cerca con una regex tutti i segnaposto rimasti e li divide in:
  - `InAttesa`: quelli che contengono "si completa alla pubblicazione";
  - `DaDecidere`: tutti gli altri, esclusi `numero` e `data` del protocollo.

### 5.5 `Gazzetta.cs`

Dal 2025 le determine di rimborso non escono più per esteso in Gazzetta: esce
un avviso AIFA che elenca le determine pubblicate sul portale TrovaNormeFarmaco,
con il nome commerciale del medicinale. `Gazzetta` cerca quel nome negli
avvisi degli ultimi 30 giorni. La determina non la scarica: la allega la Regione.

```csharp
public record VoceAvviso(string Determina, string Oggetto, string Medicinale, string Testo);
public record AvvisoGazzetta(int Numero, DateOnly Data, string Codice, List<VoceAvviso> Voci);
public record AvvisoTrovato(string Cura, string NomeCommerciale, int NumeroGazzetta, DateOnly DataGazzetta,
    DateOnly ValidoDal, string Determina, string Oggetto, string Url);
public record ControlloGazzetta(DateTime ControllatoIl, int NumeriLetti, DateOnly? Dal, DateOnly? Al,
    List<AvvisoTrovato> Trovati, string? Errore);

public partial class Gazzetta(HttpClient http, ILogger<Gazzetta> log)
```

La Gazzetta non ha un'API: si leggono tre tipi di pagine pubbliche.

| Passo | Metodo | Pagina letta |
|---|---|---|
| 1 | `UltimiNumeri` | `30giorni/serie_generale`: data e numero di ogni Gazzetta degli ultimi 30 giorni |
| 2 | `AvvisiDel` | `gazzetta/serie_generale/caricaDettaglio?…`: il sommario del numero, diviso nei blocchi `class="risultato"`; si tengono quelli che citano `TrovaNormeFarmaco` |
| 3 | `AvvisiDel` | `atto/serie_generale/caricaArticoloDefault/originario?…&atto.tipoProvvedimento=COMUNICATO`: il testo dell'avviso |

Il testo si ripulisce dall'HTML con `Testo(html)`; `Voci(atto)` divide le righe
numerate ("1) DET PRES 1569/2026 del … avente ad oggetto «…» del medicinale
NOME;") ed estrae determina, oggetto e medicinale con le regex `Determina`,
`Oggetto`, `Medicinale`. Ogni pagina ha un limite di 30 secondi (`Scarica`).

`Controlla(cure, forza, ct)` riceve le coppie (chiave, nome commerciale) e cerca
ogni nome come parola intera (`\bNome\b`, senza maiuscole) nel medicinale o
nel testo di ogni voce. Per ogni voce trovata crea un `AvvisoTrovato` con
`ValidoDal` = giorno dopo la Gazzetta e il link all'atto.

Le memorie, tutte `static`:

| Campo | Cosa tiene |
|---|---|
| `Letti` | gli avvisi di ogni numero già letto, per `(data, numero)`: un numero pubblicato non cambia |
| `Ultimo` | l'ultimo esito, valido un'ora (`Validita`) per le stesse cure; `forza` lo ignora |
| `UnoAllaVolta` | un `SemaphoreSlim(1, 1)`: un solo controllo alla volta |

Se il sito non risponde (`HttpRequestException`, `TaskCanceledException`)
l'esito ha `Errore` valorizzato e non viene tenuto come `Ultimo`: il controllo
successivo riprova.

## 6. Gli endpoint

Forma generale di un endpoint Minimal API:

```csharp
app.MapPost("/percorso/{segmento}",
    async (string segmento,        // dal percorso
           string malattia,        // dalla query string ?malattia=
           RichiestaX corpo,       // dal body JSON
           Servizio servizio,      // iniettato
           CancellationToken ct) =>
        condizione ? Results.BadRequest(new { errore = "..." })
                   : Results.Ok(await servizio.Metodo(corpo, ct)));
```

Gli errori hanno sempre la forma `{ "errore": "messaggio" }`: è il campo che il
frontend legge in `chiama`.

Esempio reale, con le validazioni in catena:

```csharp
app.MapPost("/api/access/studi/{nct}/spiega",
    async (string nct, string malattia, Studi studi, CancellationToken ct) =>
    malattie.Find(m => m.Chiave == malattia) is not { } m
        || !Regex.IsMatch(nct, @"^NCT\d{8}$") ? Results.NotFound()
    : await studi.Spiega(m, nct, ct) is { } spiegazione ? Results.Ok(spiegazione)
    : Results.Json(new { errore = "L'AI non è riuscita a spiegare questo studio." }, statusCode: 503));
```

`x is not { } m` significa "x è null"; se non lo è, il valore finisce in `m`.
Nel file reale `Regex` è scritto per esteso
(`System.Text.RegularExpressions.Regex`) perché `Program.cs` non ha quella `using`.

### API di Cursus Access

Tutti questi endpoint sono usati dalla pagina.

| Metodo | Endpoint | Funzione |
|---|---|---|
| GET | `/api/access/caso-reale` | Caso reale: tappe ordinate, atti regionali con `fatti`, giorni calcolati |
| GET | `/api/access/percorsi` | Cure in percorso (file + tirzepatide aggiunta dal codice) |
| GET | `/api/access/gazzetta` | Controllo degli avvisi AIFA (`ControlloGazzetta`). `?forza=true` rilegge subito |
| GET | `/api/access/malattie` | `{ chiave, nome }` per il menu a tendina |
| GET | `/api/access/pazienti` | Cartelle dimostrative |
| GET | `/api/access/anagrafica?regione=X` | Anagrafica della Regione, oppure `{}` se non c'è |
| GET | `/api/access/studi?malattia=X` | Cerca gli studi (404 malattia sconosciuta, 503 registro giù e nessuna copia) |
| GET | `/api/access/studi/{nct}/medico?malattia=X` | Scheda ufficiale per il medico |
| POST | `/api/access/studi/{nct}/spiega?malattia=X` | Spiegazione dell'AI (503 se l'AI non risponde) |
| POST | `/api/access/studi/{nct}/confronta?malattia=X` | Body `{ paziente }`. Requisiti accanto alla cartella |
| POST | `/api/access/analizza` | Body `{ testo }`. Restituisce la `Scheda` |
| POST | `/api/access/anticipa` | Body `{ cura }`. `Scheda` anticipata (404 se la cura non ha anticipazione) |
| GET | `/api/access/determina?cura=X` | Testo semplice di `Data/determine/<cura>.txt` (404 se manca) |
| POST | `/api/access/allega` | `multipart/form-data`, campo `file`. Restituisce `{ nome, testo }` |
| POST | `/api/access/bozza` | Nota regionale (sezione 15) |
| GET | `/api/access/pubblicato` | Elenco delle pubblicazioni |
| POST | `/api/access/pubblica` | Salva una pubblicazione |

Le API di Cursus Verify sono `/api/registro`, `/api/verifica`,
`/api/verifica-immagine`.

### Tre endpoint che calcolano

`/api/access/caso-reale` non restituisce il file così com'è: ordina le tappe e
aggiunge campi calcolati con `DateOnly.DayNumber` (differenza in giorni):

- per ogni tappa `giorniDallaPrecedente` (`null` per la prima);
- `giorniEuropaGazzetta`;
- per ogni atto regionale `giorniDallaGazzetta`, e `fatti` (lista vuota se
  nel file manca).

`/api/access/percorsi` legge `percorsi.json` e **aggiunge in coda la
tirzepatide** costruendola da `caso-reale.json`. Anche il suo `InGazzetta` è
ricavato dalle tappe: il numero dalla tappa con fase "Gazzetta Ufficiale"
(regex `n\. (\d+)`), la determina dalla tappa che comincia con "Determina
AIFA", `SoloAvviso: false`. Poi ordina (prima le urgenti, poi per ultima tappa
più recente) e per ciascuna cura restituisce:

- i campi del file, compreso `nomeCommerciale`;
- `primaDellaGazzetta` = ha un'`anticipazione`;
- `conAttiRegionali` = è la tirzepatide;
- `esito` = `{ fonteEsito, urlEsito, dataCda }` oppure `null`;
- `inGazzetta` e `validoDal` = giorno dopo la Gazzetta (oppure `null`);
- `nessunAtto` (lista vuota se manca);
- `giorniDallUltimaTappa` (rispetto a oggi) e `giorniDallaPrecedente` per tappa.

L'oggetto `anticipazione` completo non viene mandato al browser.

`/api/access/gazzetta` passa a `Gazzetta.Controlla` solo le cure che hanno
un'`anticipazione` **e** un `nomeCommerciale`: le altre sono già pubblicate.

### `/api/access/determina`

```csharp
string? Determina(string? cura)
{
    if (string.IsNullOrWhiteSpace(cura) || !Regex.IsMatch(cura, "^[a-z0-9-]{1,60}$")) return null;
    var file = Path.Combine(cartellaDati, "determine", cura + ".txt");
    return File.Exists(file) ? File.ReadAllText(file) : null;
}
app.MapGet("/api/access/determina", (string cura) =>
    Determina(cura) is { } testo ? Results.Text(testo) : Results.NotFound());
```

La stessa funzione serve a `/api/access/bozza`. Il controllo sulla chiave
impedisce di uscire dalla cartella `determine/`.

### `/api/access/allega`

```csharp
app.MapPost("/api/access/allega", async (IFormFile file) => { ... }).DisableAntiforgery();
```

- `IFormFile` come parametro fa leggere il `multipart/form-data`; serve
  `.DisableAntiforgery()` perché il modulo non ha un token antiforgery.
- Controlli: non vuoto, massimo 8 MB, estensione `.pdf` o `.txt`.
- PDF: PdfPig, pagina per pagina con `ContentOrderTextExtractor.GetText(pagina)`.
- TXT: `StreamReader.ReadToEndAsync()`.
- Se il testo ha meno di 200 caratteri (PDF scansionato) → 400.

## 7. Frontend: scheletro HTML

```html
<!doctype html>
<html lang="it">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>Cursus Access</title>
  <link rel="icon" href="/favicon.svg" type="image/svg+xml">
  <link rel="stylesheet" href="/cursus.css?v=5">
  <link rel="stylesheet" href="/shell.css">
</head>
<body class="app">
  <aside class="lato"> ... </aside>
  <main class="contenuto"> ... </main>
  <script> /* tutto il JavaScript della pagina */ </script>
  <script src="/info.js"></script>
</body>
</html>
```

Lo script è in fondo al `body`: quando parte, tutti gli elementi esistono già e
si possono cercare per `id` senza aspettare `DOMContentLoaded`.

### `<aside class="lato">`

| Elemento | id | Ruolo |
|---|---|---|
| Logo | `a.logo` con un `<svg>` (otto cerchi e due rettangoli) | animato da `cursus.css` |
| Due bottoni dell'area | `ruolo-paziente`, `ruolo-regione` | `aria-pressed` indica l'area attiva |
| Accesso paziente | `accessoPaziente` → `select#paziente`, `#cartella`, `#titoloCartella`, `#sottoCartella`, `#righeCartella` | |
| Accesso Regione | `accessoRegione` → `select#regioneRiuso`, `#nomeEnte`, `#statoEnte`, `#curaEnte` | parte `hidden` |
| Menu paziente | `menuPaziente` (`role="tablist"`) | voci `i-dove`, `i-intanto` + link a `/index.html` |
| Menu Regione | `menuRegione` (`role="tablist"`) | voci `i-percorsi`, `i-panoramica`, `i-pacchetto`; parte `hidden` |

### `<main class="contenuto">`: cinque sezioni

Ogni voce di menu è un `<button role="tab" id="i-X" aria-controls="s-X">` e
controlla la `<section role="tabpanel" id="s-X" aria-labelledby="i-X">`.

| Sezione | Area | Contenuto e id principali |
|---|---|---|
| `s-dove` | paziente | elenco cure `curePaziente` (titolo `titoloCure`); `soloReale` (select `regione`, `rispostaRegione`, `numeriConfronto`, barre `barre`, `comeLeggere`, `notaRegioni`); scheda `pubblicato` (`chiPubblica`, `titoloPubblicato`, `testoPubblicato`, `passiPubblicati`); a destra `cartaCura` (`titoloCura`, `indicazioneCura`, `statoCura`, `lineaCura`, `vaiIntanto`) oppure `cartaReale` (`titoloCaso`, `notaCaso`, timeline `linea`) |
| `s-intanto` | paziente | form `moduloStudi` (`malattia`, `cercaStudi`); `attesaStudi`; `risultatoStudi` (`quantiStudi`, `fraseStudi`, `filtroRegione` con `nomeFiltro` e `togliFiltro`, `citta`, `riepilogoProfilo`, `elencoStudi`, `fonteStudi`); a destra (`aside.fisso`) la cartina `pannelloCartina` → `svg#cartina`, `scala`, `fonteCartina` |
| `s-percorsi` | Regione | `elencoPercorsi`; dettaglio `dettaglioPercorso` (`tipoPercorso`, `titoloPercorso`, `indicazionePercorso`, `azionePercorso`, `lineaPercorso`, `azioniPercorso`) |
| `s-panoramica` | Regione | `titoloPanoramica`; `colonnePanoramica` con a sinistra `sinistraPrima` (`titoloFinestra`, `numeriFinestra`, `notaFinestra`, `titoloPronta`, `spiegaPronta`, `statoPreparativi`, `azioniPreparativi`) oppure `sinistraAtti` (`numeriPrima`, `titoloMiaRegione`, `miaRegione`); a destra `destraConfronto` (`numeriRiuso`, `barreRegione`) |
| `s-pacchetto` | Regione | a sinistra "Cosa deve fare la Regione": `progressoAzioni`, `azioniRegione`; a destra `attesa` (con `testoAttesaPacchetto`), `risultato` con le quattro tappe, e il riquadro `.vuoto` |

Dentro `risultato` c'è il titolo `nomeFarmaco` e un secondo `tablist`
(`id="destinatari"`, classi `linguette tappe`) con le quattro tappe
dell'iter della Regione:

| Linguetta | Pannello | Contenuto |
|---|---|---|
| `l-dati` (1 · Controlla i dati) | `p-dati` | `bloccoConfermare` con `ul#daConfermare`; `dl#dati`; `bloccoGazzetta` (`titoloGazzetta`, `statoGazzetta`, bottone `controllaGazzetta`, `notaGazzetta`); la fonte: `pacchettoAnticipato` (`testoEsito`, `linkEsito`) oppure `modulo` (`titoloFonte`, `textarea#testo` in sola lettura, `notaFonte`); `spiegaAllega`, `input#allegato` dentro `label.carica`, `statoAllegato` |
| `l-scheda` (2 · Scheda per il prontuario) | `p-scheda` | `pre#bozza` + bottone "Scarica bozza" |
| `l-nota` (3 · Nota della Regione) | `p-nota` | form `moduloRiuso` (`origineAnagrafica`, sei campi `data-campo`, radio `origine` con `spiegaSchema` e `label#sceltaAtto`, bottone `adatta`); `attesaRiuso`; `risultatoRiuso` (`titoloRiuso`, `numeriBozza`, `pre#attoAdattato`, "Scarica bozza", `daDecidere`, `bloccoAttesa` con `inAttesa`, `fonteRiuso`); gettoni `schemaStandard` |
| `l-pazienti` (4 · Spiegazione per i pazienti) | `p-pazienti` | etichetta `span#fonte`, `textarea#semplice`, bottone `pubblica`, `statoPubblicazione` |

I due bottoni "Scarica bozza" non hanno né `id` né azione: sono solo
dimostrativi.

Quattro convenzioni usate ovunque:

- `hidden` per mostrare/nascondere (in `cursus.css` c'è
  `[hidden] { display: none !important; }`, altrimenti un `display: grid`
  vincerebbe sull'attributo);
- `aria-live="polite"` sui contenitori che cambiano da soli;
- attributi `data-…` come ganci per il JavaScript: `data-campo` (campi
  dell'anagrafica), `data-cura-scelta` (striscia "Cura selezionata" in testa
  a "La mia Regione" e al pacchetto), e quelli aggiunti dal codice:
  `data-cura` e `data-cura-paziente` (voci degli elenchi), `data-linguetta`
  (gruppi di passi), `data-regione` (Regioni della cartina);
- la classe `con-ai` con l'icona `svg.icona-ai` (le stelline) sulle azioni che
  usano l'AI: nell'HTML su `#attesa`, sul `label.carica` dell'allegato e sul
  bottone `#adatta`; nel JavaScript sulle linguette degli studi.

Il riquadro vuoto `.vuoto` scompare da solo via CSS quando il risultato accanto
non è più `hidden` (`#risultato:not([hidden]) + .vuoto { display: none; }`,
e lo stesso per `#pannelloCartina`).

## 8. CSS: due file

`cursus.css` (comune): variabili in `:root` (`--notte`, `--notte-2`,
`--corallo`, `--corallo-testo`, `--corallo-chiaro`, `--crema`, `--carta`,
`--sabbia`, `--testo`, `--tenue`, `--bordo`, `--verde`, `--giallo`,
`--giallo-sfondo`, `--serif`), tipografia e tutti i componenti: `.scheda`,
`.primario`, `.secondario`, `.carica`, `.attesa` (con la rotellina in
`::before`), `.acosa`, `.risposta`, `.numeri`, `.gettoni`/`.gettone`,
`ol.linea` (la timeline), `.barre`, `.legenda`, `.linguette`, `.studio`,
`.invia-medico`, `.spiegazione`, `ul.requisiti`, `.segno` (`ok`, `attenzione`,
`pericolo`, `info`), `.cartina`, `ul.decidere`, `.campi`, `label.scelta`, `pre`,
`.nota`, `.consiglio`, `.etichetta-ai`.

Tre gruppi da conoscere:

- **Logo animato.** I cerchi della C si accendono uno dopo l'altro
  (`@keyframes c-accende`), poi un'onda li ripercorre senza sosta (`c-onda`);
  la croce compare (`c-croce`) e gira di un quarto a ogni passaggio
  (`c-giro`). I ritardi sono su `circle:nth-of-type(1…8)`. Con
  `prefers-reduced-motion: reduce` l'animazione si spegne.
- **La Gazzetta in verde.** Da lì il rimborso vale:
  `ol.linea li.gazzetta .punto`, `.cosa` e `.fase` in `--verde`, e
  `.gettone.gazzetta`. La tappa in cui parte Cursus è invece corallo
  (`ol.linea li.access`).
- **Le stelline.** `.icona-ai` (18 px, colore del testo),
  `button.con-ai, label.con-ai` in `inline-flex` per mettere l'icona accanto
  al testo.

`shell.css` (impaginazione "ad applicazione" e componenti di Access):

```css
body.app { display: grid; grid-template-columns: 304px minmax(0, 1fr); min-height: 100vh; }
.lato    { position: sticky; top: 0; height: 100vh; overflow-y: auto; }
.colonne { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 20px; }
.colonne.larga-sinistra { grid-template-columns: minmax(0, 1.45fr) minmax(340px, 1fr); }
.colonne.larga-destra   { grid-template-columns: minmax(340px, 1fr) minmax(0, 1.45fr); }
.colonne.singola        { grid-template-columns: minmax(0, 1fr); max-width: 760px; }
@media (max-width: 1040px) { body.app { display: block; } .colonne { grid-template-columns: 1fr; } }
```

Più: `.ruoli`, `.menu`, `.voce-percorso`, `.gettone.urgente`, `.cura-scelta`,
`ol.azioni-regione` (con `li.fatto`, `.dettagli`, `.piede-azione`,
`p.gia-fatto`), `.gettone.documento`/`.decisione`/`.esterno`,
`.info-bottone`/`.info-popup`, e per il pacchetto:

```css
.linguette.tappe { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); }
.tappa-todo { border-left: 3px solid transparent; padding-left: 10px; margin-left: -13px; }
.tappa-todo.attiva { border-left-color: var(--corallo); }
```

Lo stato visivo si legge dagli attributi ARIA, non da classi aggiunte a mano:
`.menu button[aria-selected="true"]`, `.ruoli button[aria-pressed="true"]`,
`.voce-percorso[aria-selected="true"]`,
`.linguette.tappe button[aria-selected="true"] .num`. Il JavaScript cambia
l'attributo e il CSS fa il resto. Le uniche classi di stato aggiunte dal
codice sono `.fatto` (passo spuntato), `.attiva` (gruppo della tappa aperta)
e `.scelta` (Regione filtrata sulla cartina).

## 9. JavaScript: gli strumenti comuni

```javascript
const $ = id => document.getElementById(id);

const crea = (tag, classe, testo) => {
  const e = document.createElement(tag);
  if (classe) e.className = classe;
  if (testo !== undefined) e.textContent = testo;
  return e;
};

const collegamento = (testo, url) => {          // <a> che si apre in una nuova scheda
  const a = crea('a', '', testo);
  a.href = url; a.target = '_blank'; a.rel = 'noopener';
  return a;
};

const numero = (valore, etichetta) => {         // riquadro "numero grande + etichetta"
  const div = crea('div'); div.append(crea('b', '', valore), etichetta); return div;
};

const conElisione = (prep, iso) => {            // "dell'11 novembre", "dall'8 marzo", "del 18 novembre"
  const giorno = new Date(iso + 'T00:00:00').getDate();
  return (giorno === 8 || giorno === 11 ? prep + "l'" : prep + ' ') + dataIt(iso);
};

const dataIt = iso => new Date(iso + 'T00:00:00')
  .toLocaleDateString('it-IT', { day: 'numeric', month: 'long', year: 'numeric' });

const giorniTra = (da, a) =>
  Math.round((new Date(a + 'T00:00:00') - new Date(da + 'T00:00:00')) / 86400000);
```

`conElisione('del', '2026-11-11')` dà "dell'11 novembre 2026". La funzione
elide la preposizione solo davanti all'8 e all'11, che si leggono con una
vocale iniziale.

La pagina **non usa mai `innerHTML`**: ogni testo che arriva dal server o
dall'AI entra con `textContent` o `append`, quindi non può essere interpretato
come HTML. Per svuotare un contenitore si scrive `elemento.textContent = ''`.
Anche le icone SVG create dal codice (`stelline()`, `bustaMedico()`) si
costruiscono elemento per elemento con `document.createElementNS`.

Le chiamate:

```javascript
async function chiama(url, opzioni) {
  const risposta = await fetch(url, opzioni);
  const dati = await risposta.json().catch(() => ({}));
  if (!risposta.ok) throw new Error(dati.errore ?? 'Qualcosa non ha funzionato. Riprova tra poco.');
  return dati;
}
const invia = (url, corpo) => chiama(url, {
  method: 'POST',
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify(corpo ?? {})
});
```

`chiama` si aspetta JSON. Per l'endpoint che restituisce testo semplice si
usa `fetch` direttamente:

```javascript
const testo = await (await fetch('/api/access/determina?cura=' + encodeURIComponent(p.chiave))).text();
```

### Lo stato della pagina

Sono semplici variabili globali dello script:

| Variabile | Contenuto |
|---|---|
| `caso` | risposta di `/caso-reale`, più `caso.primi` e `caso.piuVeloce` calcolati |
| `percorsi` | risposta di `/percorsi` |
| `pazienti`, `paziente` | elenco e cartella scelta (o `null`) |
| `tutteMalattie` | risposta di `/malattie` |
| `studi`, `malattiaCercata`, `registro` | ultima ricerca di studi; `registro` = `{ fonte, aggiornato }` |
| `italia`, `regioneScelta` | contorni della cartina e Regione filtrata |
| `curaScelta` | cura selezionata dal paziente |
| `curaRegione` | cura su cui lavora la Regione |
| `pacchettoDi` | chiave della cura per cui il pacchetto è già pronto (o in preparazione) |
| `allegata` | `{ cura, nome, testo }` della determina allegata a mano |
| `ultimaScheda` | ultima `Scheda` mostrata (serve a "Pubblica") |
| `pubblicati` | elenco delle pubblicazioni |
| `preparativi` | cosa è stato preparato in questa sessione, per `cura|Regione` |
| `gazzetta`, `controlloInCorso` | ultimo esito di `/gazzetta` e controllo in corso |
| `tappaRichiesta` | tappa del pacchetto da aprire appena è pronto |

### Le promesse di avvio

I caricamenti iniziali partono subito e la promessa viene conservata:

```javascript
const casoPronto     = chiama('/api/access/caso-reale').then(c => { ... }).catch(() => {});
const malattiePronte = chiama('/api/access/malattie').then(elenco => { tutteMalattie = elenco; elencoMalattie(); });
const pazientiPronti = chiama('/api/access/pazienti').then(...);
const cartinaPronta  = fetch('/italia.json').then(r => r.json()).then(j => { italia = j; });
const percorsiPronti = chiama('/api/access/percorsi').then(async lista => { ... }).catch(() => {});
percorsiPronti.then(() => controllaGazzetta(false));
mostraPubblicato();
```

Chi ha bisogno di quei dati scrive `await casoPronto;` prima di usarli. È il
modo per far partire tutto in parallelo senza sbagliare l'ordine. Il controllo
della Gazzetta parte solo quando le cure sono arrivate.

## 10. Menu, linguette e aree

Una sola funzione serve i menu laterali e le linguette delle tappe:

```javascript
function scegli(linguetta) {
  const gruppo = [...linguetta.closest('[role="tablist"]').querySelectorAll('[role="tab"]')];
  for (const l of gruppo) {
    const attiva = l === linguetta;
    l.setAttribute('aria-selected', attiva);
    l.tabIndex = attiva ? 0 : -1;
    $(l.getAttribute('aria-controls')).hidden = !attiva;
  }
  if (linguetta.id === 'i-pacchetto') preparaPacchetto();        // le carte si preparano da sole
  if (linguetta.closest('#destinatari')) evidenziaTappa();        // a sinistra si accende il gruppo di passi
}
```

A ogni `tablist` dell'HTML si agganciano clic e tastiera: frecce su/giù nei
menu verticali (classe `menu`), sinistra/destra nelle linguette orizzontali,
con il giro circolare `gruppo[(i + passo + gruppo.length) % gruppo.length]`.
Un clic su una voce di menu riporta anche la pagina in cima.

Le linguette dentro le schede degli studi sono create dal codice e hanno una
loro piccola logica (sezione 12).

Le due aree:

```javascript
const AREE = {
  paziente: { menu: 'menuPaziente', accesso: 'accessoPaziente' },
  regione:  { menu: 'menuRegione',  accesso: 'accessoRegione' }
};
function impostaArea(area, linguetta) { ... }
```

`impostaArea` per ogni area imposta `aria-pressed` sul bottone, mostra o
nasconde menu e riquadro di accesso, nasconde tutti i pannelli dell'area non
attiva, poi chiama `scegli` (sulla linguetta data, altrimenti su quella già
selezionata) e salva l'area:

```javascript
try { sessionStorage.setItem('cursus-area', area); } catch { /* archivio del browser non disponibile */ }
```

Cambiando area dai bottoni si riparte sempre dalla prima sezione.

## 11. Lato paziente: "Dov'è la mia cura"

### Caso reale (dentro `casoPronto`)

1. Timeline `ol#linea`: per ogni tappa un `<li>` (classe `access` per la
   tappa in cui parte Cursus, `gazzetta` per la pubblicazione) con il pallino,
   i giorni dalla tappa precedente (classe `lunga` se più di 180), data,
   evento, fase e link alla fonte. La tappa con `access` ha il riquadro "Qui
   parte Cursus" e riempie `numeriPrima` (qui si usa
   `giorniTra(t.data, c.gazzetta)`).
2. `primi`: con `reduce` si tiene **il primo atto di ogni Regione**, poi si
   ordina per `giorniDallaGazzetta`. `minimo` = la Regione più veloce: è il
   "traguardo con Cursus".
3. Barre doppie, disegnate in **due** contenitori (`barre` lato paziente,
   `barreRegione` lato Regione): larghezza in percentuale sul massimo.
4. Numeri in `numeriConfronto` e `numeriRiuso`: media, minimo, giorni
   recuperabili (`media - minimo`); il testo `comeLeggere` spiega la stima.

### `rispostaPer(regione, perEnte)`

Restituisce il riquadro per una Regione: se ha un atto, i giorni, il link e
l'eventuale `avviso` (con il link `urlAvviso`); se non ce l'ha, un testo
diverso per il paziente e per l'ente (che viene mandato alla «Nota della
Regione»). Si usa in due punti: cambio della `select#regione` ed
`entraComeRegione`.

### Cartella paziente

Al `change` di `select#paziente`:

1. si cerca il paziente nell'elenco (`?? null` se "Senza accesso");
2. se c'è, si mostrano nome, età, sesso, Regione e le righe della cartella, si
   imposta `select#regione` e si lancia a mano l'evento:
   `$('regione').dispatchEvent(new Event('change'))`;
3. **si riparte dallo stato iniziale**: `studi = []`, `malattiaCercata`,
   `regioneScelta` e `curaScelta` a `null`; si nascondono risultati, cartina e
   filtro; si svuota la città;
4. `elencoMalattie()` mette nel menu solo le malattie della cartella (senza
   accesso, tutte) e si sceglie la prima;
5. `mostraCurePaziente()`.

### Cure del paziente

`mostraCurePaziente()` filtra `percorsi` per la prima malattia della cartella
(senza accesso le mostra tutte) e crea un bottone per cura, con il gettone
"In arrivo" (cura prima della Gazzetta) o "Già rimborsato".
`scegliCura(p, bottone)`:

- se `p.conAttiRegionali` (tirzepatide) mostra `soloReale` e `cartaReale`;
- altrimenti mostra `cartaCura` con stato, testo per il paziente e la timeline
  disegnata da `tappeIn(ol, p)`, che segna in verde la tappa della Gazzetta e
  aggiunge in fondo la "Prossima tappa".

### Pubblicazione vista dal paziente

All'avvio lo script sposta la scheda `pubblicato` prima di `soloReale`
(`$('soloReale').before($('pubblicato'))`), così è visibile per ogni cura.
`aggiornaPubblicato()` prende le pubblicazioni della cura scelta
(`x.farmaco === cura.principioAttivo`): con una cartella aperta mostra quella
della Regione del paziente; senza accesso, la prima pubblicazione trovata per
quella cura. I passi si scrivono con la funzione `elenco(id, voci)`.

## 12. Lato paziente: "Cosa posso fare intanto"

### La ricerca

```javascript
$('moduloStudi').addEventListener('submit', async e => {
  e.preventDefault();
  $('attesaStudi').hidden = false; $('risultatoStudi').hidden = true; $('cercaStudi').disabled = true;
  try {
    const r = await chiama('/api/access/studi?malattia=' + encodeURIComponent($('malattia').value));
    studi = r.studi;
    registro = { fonte: r.fonte, aggiornato: r.aggiornato };
    malattiaCercata = $('malattia').value;
    await cartinaPronta;
    assegnaRegioni();
    regioneScelta = paziente && studi.some(s => s.regioni.has(paziente.regione)) ? paziente.regione : null;
    disegnaCartina();
    ...
    aggiornaFiltro();
    $('risultatoStudi').hidden = false;
  } catch (errore) { alert(errore.message); }
  finally { $('attesaStudi').hidden = true; $('cercaStudi').disabled = false; }
});
```

Con una cartella aperta la cartina parte già filtrata sulla Regione del
paziente, se lì c'è almeno uno studio. Il filtro si toglie con `togliFiltro`.

È lo schema di ogni azione dell'utente: **mostra l'attesa e disabilita → try →
catch con il messaggio → finally che ripristina**.

### A quale Regione appartiene un centro: `assegnaRegioni()`

Nell'ordine:

1. campo `provincia` del registro, tradotto con la tabella `PER_NOME`
   (contiene nomi italiani e inglesi: "lombardy", "latium"…);
2. nome della città, sempre con `PER_NOME` ("rome", "milano"…);
3. coordinate, con `regioneDi(lat, lon)`: prima il test "punto dentro il
   poligono" (`dentro`, algoritmo dei raggi), poi, per le città sulla costa, il
   vertice più vicino entro una soglia;
4. come ultima risorsa, la Regione già trovata per un altro centro della
   stessa città.

Le coordinate vengono dopo i nomi perché nel registro a volte sono sbagliate.
Alla fine ogni studio ha `s.regioni`, un `Set` di Regioni.

### La cartina: `disegnaCartina()`

Gli elementi SVG si creano con il namespace:

```javascript
const NS = 'http://www.w3.org/2000/svg';
const forma = document.createElementNS(NS, 'path');
forma.setAttribute('d', r.anelli.map(a => 'M' + a.join(' ') + 'Z').join(''));
```

- `viewBox` da `italia.riquadro`;
- colore su 5 livelli (`SCALA`) in base a **quanti studi** hanno un centro
  nella Regione; grigio se nessuno;
- ogni `path` è un bottone accessibile: `tabindex="0"`, `role="button"`,
  `aria-label`, clic e tasti Invio/Spazio;
- il numero è un `<text>` posto nel baricentro dell'anello più grande;
- il clic imposta `regioneScelta` (o lo toglie) e chiama `aggiornaFiltro()`,
  che mette la classe `scelta` e `aria-pressed` sulla Regione filtrata.

### L'elenco: `mostraStudi()` e `schedaStudio(s, chiave)`

`mostraStudi` filtra per Regione scelta e per città (la tabella `CITTA`
traduce "roma" → "rome"), con una cartella aperta ordina per `valuta(s).rango`
e scrive il riepilogo `riepilogoProfilo`, mostra al massimo 12 schede.

`valuta(s)` è il controllo di base, **solo su dati certi**:

| Rango | Significato |
|---|---|
| 9 | la malattia cercata non è nella cartella |
| 2 | età o sesso non corrispondono |
| 1 | corrispondono, ma nessun centro nella Regione del paziente |
| 0 | corrispondono e c'è un centro nella Regione |

Ogni scheda ha in alto a destra una busta (`bustaMedico()`, classe
`invia-medico`): è dimostrativa e non invia nulla. Sotto ci sono fino a tre
**linguette** (`role="tab"`), create dalla funzione interna `linguetta(...)`:

| Linguetta | Chiamata | Note |
|---|---|---|
| Spiegamelo (con stelline) | `invia('/api/access/studi/NCT/spiega?malattia=…')` | sostituisce anche il titolo della scheda |
| Confronta con cartella (con stelline) | `invia('…/confronta?malattia=…', { paziente: paziente.chiave })` | solo se `rango <= 1` |
| Scheda medico | `chiama('…/medico?malattia=…')` | `schedaMedico(m)` traduce le sigle con `IN_ITALIANO` |

Se ne vede una alla volta (`apri`); un secondo clic sulla linguetta aperta la
chiude. Il contenuto si carica al primo clic (`carica`) e resta, così si può
passare dall'una all'altra. Durante l'attesa il testo della linguetta cambia
("L'AI legge…"); in caso di errore compare un `alert` e la linguetta si
richiude.

`stelline()` crea l'icona `svg.icona-ai` con tre `path`.

## 13. Lato Regione: accesso, cure in percorso, "La mia Regione"

### `entraComeRegione()`

Parte al cambio di `select#regioneRiuso` e all'avvio. Riempie i campi
dell'anagrafica con i dati del server (`/api/access/anagrafica?regione=…`,
se c'è `ufficio`), altrimenti li lascia vuoti. L'anagrafica non si salva nel
browser: ciò che si scrive a mano vale finché non si cambia Regione o si
ricarica la pagina.

Poi aggiorna `origineAnagrafica`, il riquadro dell'ente (`nomeEnte`,
`statoEnte`), `titoloMiaRegione`, nasconde la nota vecchia, riempie
`miaRegione` con `rispostaPer`, chiama `aggiornaPanoramica()` e azzera
`pacchettoDi` (le spunte dipendono dalla Regione): se il pacchetto è aperto si
rifà subito.

I campi si leggono tutti insieme grazie a `data-campo`:

```javascript
const campiAnagrafica = [...document.querySelectorAll('[data-campo]')];
const leggiAnagrafica = () =>
  Object.fromEntries(campiAnagrafica.map(c => [c.dataset.campo, c.value.trim()]));
```

### Cure in percorso (dentro `percorsiPronti`)

Per ogni cura un bottone `voce-percorso` con due gettoni:

- "Parti ora" (classe `urgente`) o "In Gazzetta" (classe `gazzetta`);
- "Prima della Gazzetta", "Riusa gli atti delle altre Regioni" oppure
  "Nessun atto regionale da riusare".

`aggiornaGazzetta()` aggiunge in testa un terzo gettone, "Avviso in Gazzetta"
(classi `gettone urgente avviso`), alle cure per cui il controllo ha trovato
l'avviso.

`mostraPercorso(p, bottone)`:

1. imposta `curaRegione = p.chiave` e chiama `aggiornaCuraRegione()`;
2. riempie il dettaglio (stato, azione, timeline con la Gazzetta in verde e
   l'ultima tappa in corallo per le cure urgenti, prossima tappa);
3. crea i bottoni che portano alle altre sezioni con `vaiA(...)`: "Prepara il
   pacchetto anticipato" o "Apri il pacchetto del giorno zero" sempre;
   "Confronta la mia Regione con le altre" solo con atti regionali.

All'avvio viene scelta la prima cura dell'elenco.

`aggiornaCuraRegione()` è il punto in cui "cambia la cura":

- aggiorna `curaEnte` e le strisce `[data-cura-scelta]` (con il bottone
  "Cambia cura" che riporta a `i-percorsi`);
- scarta l'allegato se era di un'altra cura;
- chiama `aggiornaFonte()` e `aggiornaGazzetta()`;
- per le cure prima della Gazzetta scrive `testoEsito` e `linkEsito`;
- mostra "Dall'atto della Regione più veloce" (`#sceltaAtto`) **solo** se la
  cura ha atti regionali, e preseleziona `atto` in quel caso, `schema` negli
  altri;
- nasconde i risultati vecchi, azzera `pacchettoDi`, chiama
  `aggiornaPanoramica()` e, se il pacchetto è aperto, `preparaPacchetto()`.

### La distinzione che guida tutto

Due campi della cura: `p.primaDellaGazzetta` e `p.conAttiRegionali`. Danno tre
casi.

| | Prima della Gazzetta (depemokimab, elinzanetant) | In Gazzetta, senza atti regionali (zanidatamab) | Con atti regionali (tirzepatide) |
|---|---|---|---|
| Fonte del pacchetto | esito AIFA → `/anticipa` | `/determina?cura=` → `/analizza` | `/determina?cura=` → `/analizza` |
| Dati mancanti | voci "da confermare" | nessuno | nessuno |
| Blocco Gazzetta nella tappa 1 | ricerca dell'avviso | estremi della pubblicazione | estremi della pubblicazione |
| Nota regionale | solo da schema, con parti "si completa alla pubblicazione" | da schema | da schema o dall'atto della Lombardia |
| "La mia Regione" | `sinistraPrima`: quanto manca, cosa è pronto | `sinistraPrima`: da quanto è rimborsata, cosa è pronto | `sinistraAtti` + `destraConfronto` |

### `aggiornaPanoramica()`

Con una cura **con** atti regionali mostra `sinistraAtti` e `destraConfronto`
e si ferma. Con una cura **senza** atti regionali nasconde la colonna destra,
aggiunge la classe `singola` a `colonnePanoramica` e mostra `sinistraPrima`:

| Caso | `numeriFinestra` |
|---|---|
| già in Gazzetta | data di `validoDal` e giorni da quando è rimborsata |
| prima della Gazzetta, avviso trovato | data dell'avviso e giorno da cui vale il rimborso |
| prima della Gazzetta, nessun avviso | giorni dal via libera di AIFA e la finestra `21 - passati` … `56 - passati`, dove `passati` è `p.giorniDallUltimaTappa` |

`notaFinestra` (la spiegazione della stima) si vede solo nell'ultimo caso.

`spiegaPronta` dice da dove si parte: per una cura prima della Gazzetta,
che nessuna Regione ha ancora un atto; per una cura già pubblicata, la
verifica di `p.nessunAtto` per quella Regione (con il link alla fonte) oppure
che la verifica non è stata fatta.

Poi tre voci "Fatto / Da fare" in `statoPreparativi`: `pacchetto` e `nota`
vengono da `preparativi` (memoria della pagina, si perdono ricaricando),
`pubblicato` dall'elenco salvato sul server. Sotto, due bottoni in
`azioniPreparativi`: uno porta al pacchetto (`vaiA('i-pacchetto')`), l'altro
alla nota (`vaiA('l-nota')`).

`segnaPronto('pacchetto' | 'nota')` registra il preparativo e ridisegna.

## 14. Pacchetto del giorno zero

La sezione ha due colonne. A destra le quattro tappe dell'iter, una alla
volta. A sinistra "Cosa deve fare la Regione": gli stessi passi, raggruppati
per tappa e nello stesso ordine.

### `preparaPacchetto()`: una sola fonte

```text
determina allegata per questa cura   -> POST /api/access/analizza { testo: allegata.testo }
cura prima della Gazzetta            -> POST /api/access/anticipa { cura }
cura già in Gazzetta                 -> GET  /api/access/determina?cura=<chiave> (testo, va in #testo)
                                        POST /api/access/analizza { testo: testo.trim() }
```

Il messaggio in `testoAttesaPacchetto` cambia a seconda del caso ("L'AI sta
leggendo la determina…", "L'AI prepara le carte dall'esito di AIFA…").

`pacchettoDi` evita di rifarlo: se vale già la chiave della cura la funzione
esce subito. Torna `null` (quindi si rifà) quando cambia la cura, cambia la
Regione, si allega un file o c'è un errore.

Una cura può cambiare mentre si aspetta l'AI. Per questo il risultato si
mostra solo se la cura è ancora quella:

```javascript
const ancoraQuesta = () => curaRegione === p.chiave && pacchettoDi === p.chiave;
...
if (!ancoraQuesta()) return;
mostra(scheda);
segnaPronto('pacchetto');
```

Il controllo c'è anche tra la lettura della determina e la chiamata
all'AI, e nel `catch`: un errore di una cura vecchia non disturba la nuova.

### `aggiornaFonte()`: cosa si vede come fonte nella tappa 1

| Caso | Si vede |
|---|---|
| prima della Gazzetta, nessun allegato | `pacchettoAnticipato`: l'esito di AIFA |
| determina allegata | `modulo` con "La fonte: la determina allegata" e il nome del file |
| in Gazzetta, solo avviso | `modulo` con "La fonte: la determina (portale TrovaNormeFarmaco)" |
| in Gazzetta, determina per esteso | `modulo` con "La fonte: la determina in Gazzetta" |

`notaFonte` riporta determina e Gazzetta da `p.inGazzetta`, con
`conElisione`; `spiegaAllega` spiega quando serve allegare.

### L'avviso in Gazzetta

```javascript
const avvisiPer = chiave => gazzetta?.trovati?.filter(t => t.cura === chiave) ?? [];
async function controllaGazzetta(forza) {
  controlloInCorso = true;
  aggiornaGazzetta();
  try { gazzetta = await chiama('/api/access/gazzetta' + (forza ? '?forza=true' : '')); }
  catch (errore) { gazzetta = { ...(gazzetta ?? {}), errore: errore.message }; }
  finally { controlloInCorso = false; }
  aggiornaGazzetta();
}
```

Il controllo parte da solo all'avvio (`forza = false`) e con il bottone
"Controlla adesso" (`forza = true`). `aggiornaGazzetta()`:

1. mette o toglie l'etichetta "Avviso in Gazzetta" nell'elenco delle cure;
2. chiama `aggiornaPanoramica()`;
3. nel blocco `#bloccoGazzetta` della tappa 1 scrive:
   - per una cura già pubblicata, il riquadro di `pubblicazioneDi(p)`
     (numero e data della Gazzetta, determina, giorno da cui vale il
     rimborso, link) e nasconde bottone e nota;
   - per una cura prima della Gazzetta: l'attesa, oppure gli avvisi trovati
     (con il link e l'invito ad allegare la determina presa da
     TrovaNormeFarmaco), oppure l'errore, oppure "Nessun avviso … nei N
     numeri della Gazzetta dal … al …" con l'ora dell'ultimo controllo.

### Le tappe: `TAPPE`, `apriTappa`, `vaiA`

```javascript
const TAPPE = [
  { vai: 'dati',     linguetta: 'l-dati',     num: '1', nome: 'Controlla i dati' },
  { vai: 'scheda',   linguetta: 'l-scheda',   num: '2', nome: 'Scheda per il prontuario' },
  { vai: 'nota',     linguetta: 'l-nota',     num: '3', nome: 'Nota della Regione' },
  { vai: 'pazienti', linguetta: 'l-pazienti', num: '4', nome: 'Spiegazione per i pazienti' },
  { vai: null,       linguetta: null,         num: '',  nome: 'Fuori da Cursus' }
];
```

Il campo `vai` coincide con il `Vai` di `AzioneRegione` (sezione 5.2): è il
legame tra i passi del backend e le linguette del frontend.

Il pacchetto può non essere ancora pronto quando si chiede una tappa. Per
questo c'è `tappaRichiesta`:

```javascript
function apriTappa(linguetta) {
  tappaRichiesta = linguetta;
  scegli($('i-pacchetto'));               // apre la sezione e avvia preparaPacchetto
  window.scrollTo({ top: 0 });
  if (!$('risultato').hidden) { scegli($(linguetta)); tappaRichiesta = null; }
}
function vaiA(id) {                       // una voce di menu (i-…) oppure una tappa (l-…)
  if (id.startsWith('l-')) apriTappa(id);
  else { scegli($(id)); window.scrollTo({ top: 0 }); }
}
```

Se il pacchetto è ancora in preparazione, è `mostra` ad aprire la tappa
richiesta quando arriva. `evidenziaTappa()` accende a sinistra il gruppo
`.tappa-todo` con lo stesso `data-linguetta` della tappa aperta a destra
(classe `attiva`).

### `mostra(s)`: dalla `Scheda` alla pagina

| Campo della risposta | Dove finisce |
|---|---|
| `dati.farmaco`, `dati.principioAttivo`, `anticipato` | titolo `nomeFarmaco` ("Le carte anticipate per:" / "Le carte pronte per:") |
| `daConfermare` | `bloccoConfermare` (solo se `anticipato`) |
| `azioni` | `mostraAzioni` → colonna sinistra |
| `bozzaProntuario` | `pre#bozza` (tappa 2) |
| `dati.inParoleSemplici`, `fonte` | `textarea#semplice` e l'etichetta `#fonte` (tappa 4) |
| `dati.*`, `notaAifa`, `pht`, `registroAifa`, `pianoTerapeutico`, `durataPiano`, `innovativo` | `dl#dati` (tappa 1) |
| `daPreparare` | conservato in `ultimaScheda`, inviato con "Pubblica" |

Alla fine `mostra` apre `tappaRichiesta` oppure `l-dati`, la azzera e rende
visibile `risultato`.

### `mostraAzioni(azioni)`: i passi raggruppati per tappa

Per ogni voce di `TAPPE` che ha almeno un passo si crea un gruppo:

```text
div.tappa-todo [data-linguetta="l-…"]
  div.testa-tappa   numero, nome della tappa, bottone "Apri" (-> scegli della linguetta)
  ol.azioni-regione
    li (.fatto)     casella, label collegata con htmlFor, div.dettagli
                    (spiegazione, eventuale p.gia-fatto, gettone del tipo da TIPI)
```

Le spunte si salvano in `localStorage` con chiave
`cursus-passi-<Regione>-<cura>`, come oggetto `{ chiaveAzione: true }`. Due
passi risultano fatti anche senza spunta:

- `pazienti`, se la spiegazione per quella cura e Regione è già pubblicata
  (`pubblicataQui()`);
- per la tirzepatide, i passi elencati in `fatti` dagli atti di quella
  Regione: il passo mostra "Già fatto dalla Regione …, atto del …" con il
  link all'atto.

`progressoAzioni` dice "N di M passi fatti".

### Allegare PDF o TXT

```javascript
$('allegato').addEventListener('change', async evento => {
  const file = evento.target.files[0];
  evento.target.value = '';            // così si può riallegare lo stesso file
  const p = curaAttuale();
  if (!file || !p) return;
  $('statoAllegato').textContent = 'Leggo il file…';
  try {
    const corpo = new FormData();
    corpo.append('file', file);        // "file" = nome del parametro IFormFile
    const letto = await chiama('/api/access/allega', { method: 'POST', body: corpo });
    allegata = { cura: p.chiave, nome: letto.nome, testo: letto.testo };
    $('statoAllegato').textContent = `Allegata: ${letto.nome}.`;
    aggiornaFonte();
    pacchettoDi = null;
    await preparaPacchetto();
  } catch (errore) { $('statoAllegato').textContent = errore.message; }
});
```

Con `FormData` **non** si imposta `Content-Type`: lo aggiunge il browser con il
boundary corretto.

## 15. Pubblicazione e nota della Regione

### Pubblicare per i pazienti (tappa 4)

```javascript
await invia('/api/access/pubblica', {
  farmaco: ultimaScheda.dati.principioAttivo,
  inParoleSemplici: $('semplice').value.trim(),
  daPreparare: ultimaScheda.daPreparare,
  regione: $('regioneRiuso').value
});
```

Il backend:

- risponde 400 se il testo è vuoto, supera 3000 caratteri o manca il farmaco;
- tiene al massimo 10 voci di `daPreparare` e aggiunge `quando = DateTime.Now`;
- toglie l'eventuale pubblicazione precedente con stesso farmaco e stessa
  Regione e aggiunge la nuova (quindi ne resta una per coppia);
- riscrive tutto `Data/pubblicati.json`.

`with` crea una copia del record cambiando solo alcuni campi:
`p with { DaPreparare = [...], Quando = DateTime.Now }`.

Dopo il salvataggio il frontend richiama `mostraPubblicato()` (rilegge
l'elenco), `aggiornaPanoramica()` e `mostraAzioni(...)`: il passo `pazienti`
risulta fatto.

### La nota (tappa 3)

Il form `moduloRiuso` invia:

```json
{ "regione": "Lazio", "origine": "schema",
  "anagrafica": { "ufficio": "", "destinatari": "", "farmacie": "", "acquisti": "", "sistema": "", "firma": "" },
  "cura": "depemokimab", "determina": null }
```

`determina` contiene il testo allegato, se c'è. Il backend decide **in
quest'ordine**:

```text
1. regione vuota o più lunga di 40 caratteri        -> 400
2. nessuna determina allegata E la cura ha
   un'anticipazione                                 -> DaSchema(..., anticipata: true)
                                                       (il valore di "origine" viene ignorato)
3. origine == "atto"                                -> DaAtto(regione, anagrafica)
4. altrimenti                                       -> determina allegata, oppure
                                                       Data/determine/<cura>.txt
                                                       (se manca: 400 "… allegala nella tappa 1.")
                                                       poi Analizza e DaSchema
```

Al punto 4 il testo si passa con `Trim()`, come fa il pacchetto: così la
domanda all'AI è identica e la risposta (in cache o registrata) è la stessa.

Risposta (`Bozza`):

| Campo | Uso nel frontend |
|---|---|
| `regione`, `origine` | titolo `titoloRiuso` ("nota pronta prima dell'avviso in Gazzetta", "nota creata da zero" o "nota ricavata dall'atto della Lombardia") |
| `testo` | `pre#attoAdattato` |
| `daDecidere` | elenco "Cosa resta da decidere alla Regione" + contatore |
| `inAttesa` | elenco "Si completa da solo alla pubblicazione" (`bloccoAttesa`) |
| `campiAnagrafica` | contatore dei campi compilati |
| `schema` | non usato (le voci dello schema sono scritte anche nel JavaScript, in `schemaStandard`) |

`fonteRiuso` spiega da dove vengono i dati del farmaco. Alla fine
`segnaPronto('nota')`.

## 16. Salvataggi nel browser

| Dove | Chiave | Contenuto |
|---|---|---|
| `localStorage` | `cursus-passi-<Regione>-<cura>` | le spunte dei passi |
| `sessionStorage` | `cursus-area` | `paziente` o `regione` |

Ogni accesso è protetto, perché il browser può negare l'archivio:

```javascript
let fatte = {};
try { fatte = JSON.parse(localStorage.getItem(chiave) ?? '{}'); } catch { /* archivio del browser non disponibile */ }
```

Non sono salvati nel browser: anagrafica, bozze, pacchetti, `preparativi`,
determina allegata, esito della Gazzetta. Vivono nelle variabili della pagina
e si perdono ricaricando. Restano invece sul server: `pubblicati.json`, le
risposte in `risposte-ai/` e gli studi in `cache-studi/`. Nessuno di questi
dati è un'autenticazione: gli accessi sono dimostrativi.

## 17. Validazione e sicurezza

Frontend (solo comodità per l'utente):

- pulsanti disabilitati durante la richiesta;
- `accept=".pdf,.txt,…"` sull'input file;
- `encodeURIComponent` sui valori messi nell'URL;
- `CSS.escape` sui parametri usati dentro un selettore;
- mai `innerHTML`.

Backend (i controlli veri):

- testo della determina non vuoto → 400;
- malattia esistente e NCT nel formato `^NCT\d{8}$` → altrimenti 404
  (l'NCT finisce in un nome di file: il controllo impedisce percorsi strani);
- chiave della cura nel formato `^[a-z0-9-]{1,60}$` prima di leggere
  `determine/<cura>.txt`, per lo stesso motivo;
- paziente presente nell'elenco dimostrativo;
- Regione non vuota e al massimo 40 caratteri;
- allegato: non vuoto, massimo 8 MB, `.pdf` o `.txt`, almeno 200 caratteri di testo;
- pubblicazione: testo non vuoto, massimo 3000 caratteri, farmaco presente.

Principi del progetto:

- pazienti e anagrafiche di Lazio e Basilicata sono inventati;
- l'app non decide se una persona può avere un farmaco o partecipare a uno
  studio: lo dice sempre il medico;
- al registro degli studi si invia solo il nome della malattia;
- dalla Gazzetta Ufficiale si leggono solo pagine pubbliche: non si invia
  nulla, il nome commerciale si cerca sul server;
- Ollama gira in locale e le risposte registrate restano in `Data/`: i testi
  non escono dal computer.

## 18. Gestione degli errori

Frontend, tre casi:

- **azioni dell'utente** (cerca, spiega, confronta, pubblica, prepara):
  `try/catch` con `alert(errore.message)`, oppure il messaggio in un elemento
  di stato (`statoAllegato`);
- **controllo della Gazzetta**: l'errore finisce in `gazzetta.errore` e si
  vede nella tappa 1, senza `alert`;
- **caricamenti iniziali**: `.catch(() => {})`, la pagina resta semplicemente
  senza quella parte.

Backend: `Ollama`, `Studi.Cerca` e `Gazzetta.Controlla` non lanciano eccezioni.
I primi due restituiscono `null` e l'endpoint traduce il `null` in uno status;
`Gazzetta` risponde 200 con il campo `errore` valorizzato.

| Status | Quando |
|---|---|
| 400 | dato mancante o non valido (`{ errore }`) |
| 404 | malattia, studio, paziente, cura o determina sconosciuti |
| 503 | registro degli studi o AI non disponibili (`{ errore }`) |
| 500 | eccezione non prevista |

`/analizza` e `/anticipa` non falliscono se l'AI è spenta: rispondono con
`fonte: "regole"` e il frontend scrive "AI non disponibile: testo standard".
Se la domanda è già stata fatta, però, la risposta registrata arriva anche
senza Ollama.

## 19. Avvio e collegamenti diretti

In fondo allo script c'è una funzione asincrona eseguita subito
(`(async () => { ... })();`) che:

1. legge `new URLSearchParams(location.search)`;
2. con `?parte=nota` imposta `tappaRichiesta = 'l-nota'` e apre la sezione
   `i-pacchetto`;
3. sceglie l'area: da `?parte`, altrimenti da `?area`, altrimenti da
   `sessionStorage`, altrimenti `paziente`;
4. imposta `?regioneEnte` e chiama `entraComeRegione()` (predefinita: Lazio);
5. seleziona il paziente (predefinito: `luca`) e lancia il suo `change`;
6. applica gli altri parametri.

| Parametro | Effetto |
|---|---|
| `?parte=dove\|intanto\|percorsi\|panoramica\|pacchetto` | apre la sezione (e la sua area) |
| `?parte=nota` | apre la tappa 3 del pacchetto, appena è pronto |
| `?area=regione` | apre l'area Regione |
| `?paziente=anna` | sceglie la cartella |
| `?regione=Lazio` | Regione nel lato paziente |
| `?regioneEnte=Lazio` | Regione nel lato ente |
| `?malattia=diabete-tipo-2` | lancia la ricerca degli studi |
| `&medico` | (con `malattia`) apre la prima "Scheda medico" |
| `&regioneStudi=Lazio` | (con `malattia`) filtra la cartina |
| `?curaPaziente=depemokimab` | cura scelta dal paziente |
| `?cura=depemokimab` | cura su cui lavora la Regione |
| `?bozza=schema\|atto` | prepara subito la nota |
| `#info` | apre il primo popup "A cosa serve" visibile (gestito da `info.js`) |

Esempio: `/access/?parte=nota&cura=depemokimab&regioneEnte=Lazio&bozza=schema`.

L'indirizzo `/` senza parametri porta a `/access/`; `/?q=…` resta a Cursus
Verify.

## 20. `info.js`

Script separato, usato da entrambe le pagine. Per ogni
`<p class="acosa"><b>A cosa serve</b>…</p>` che ha un titolo (`h1`-`h4`) prima
di sé: toglie il riquadro, aggiunge al titolo un bottone "i" e un popup con il
testo. Gestisce `aria-expanded`, chiusura con clic fuori e con Esc. È
racchiuso in `(() => { ... })();` per non creare variabili globali.

Lavora una sola volta, al caricamento. Un `.acosa` che riceve il suo `<b>`
più tardi dal JavaScript (come `#comeLeggere`) resta un riquadro normale.

## 21. Dipendenze, avvio in locale e versione pronta

- .NET 10 SDK;
- pacchetto NuGet `PdfPig` 0.1.16 (unica dipendenza esterna);
- Ollama con il modello `qwen3-vl:4b-instruct`, facoltativo: senza, l'app usa
  le risposte registrate e, per le domande nuove, le regole;
- Internet per ClinicalTrials.gov e per la Gazzetta Ufficiale (gli studi già
  cercati restano disponibili da `cache-studi/`);
- nessun framework frontend, nessun passo di build per HTML/CSS/JS.

```text
ollama pull qwen3-vl:4b-instruct     (facoltativo)
dotnet run
-> http://localhost:5219/            (porta a /access/)
```

**La versione pronta da avviare.** Il csproj copia `Data/` solo nella
pubblicazione:

```xml
<ItemGroup>
  <Content Remove="Data\**" />
  <None Include="Data\**" CopyToPublishDirectory="PreserveNewest" CopyToOutputDirectory="Never" />
</ItemGroup>
```

`pubblica.ps1` esegue, per ogni sistema (`win-x64`, `osx-arm64`, `osx-x64`,
`linux-x64`, oppure quelli passati con `-Sistemi`):

```powershell
dotnet publish CursusVerify.csproj -c Release -r $sistema --self-contained true `
    -p:PublishSingleFile=true -p:DebugType=none -o pubblicazione\Cursus-$sistema
Compress-Archive -Path pubblicazione\Cursus-$sistema\* -DestinationPath pubblicazione\Cursus-$sistema.zip
```

Nello zip ci sono l'eseguibile con il runtime .NET, `wwwroot/` e `Data/` con
le risposte registrate. All'avvio `Program.cs` trova `Data/` accanto
all'eseguibile e usa quella cartella (sezione 3).

## 22. Ordine consigliato per ricostruire il progetto

### Backend

1. `dotnet new web`, target `net10.0`; aggiungere `PdfPig`; `"Urls"` in `appsettings.json`;
2. `UseDefaultFiles` + `UseStaticFiles` (con `no-cache`) e una pagina di prova in `wwwroot/access/`;
3. scrivere i record e i file JSON in `Data/` (sezione 4);
4. funzione `Carica<T>` e primi endpoint GET: `malattie`, `pazienti`;
5. `caso-reale` e `percorsi` con i campi calcolati;
6. `Ollama.cs` con il ritorno `null` in caso di errore, poi le risposte registrate;
7. `Access.cs`: prima `Completa` + `Componi` (funzionano senza AI), poi `Leggi`, poi `Anticipa`;
8. endpoint `analizza`, `anticipa`, `determina`, `allega`;
9. `Studi.cs`: `Cerca` con la cache su disco, poi `Spiega`, `Confronta`, `PerIlMedico`;
10. `Riuso.cs`: `Chiudi`, `DaSchema`, `DaAtto`; endpoint `anagrafica` e `bozza`;
11. `pubblica` / `pubblicato`;
12. `Gazzetta.cs` ed endpoint `gazzetta`;
13. `WebApplicationOptions` con `ContentRootPath`, csproj e `pubblica.ps1`.

A ogni passo prova l'endpoint dal browser o con `curl` prima di toccare il frontend.

### Frontend

1. scheletro: `aside.lato`, `main.contenuto`, le cinque `section` con `hidden`;
2. `$`, `crea`, `conElisione`, `chiama`, `invia`;
3. `scegli`, tastiera, `impostaArea`;
4. `casoPronto`: timeline e barre;
5. cartella paziente, `rispostaPer`, `mostraCurePaziente`, `scegliCura`;
6. ricerca studi, `mostraStudi`, `schedaStudio` con le sue linguette, `valuta`, `stelline`;
7. cartina: `assegnaRegioni`, `regioneDi`, `disegnaCartina`, `aggiornaFiltro`;
8. `entraComeRegione` e anagrafica;
9. `percorsiPronti`, `mostraPercorso`, `aggiornaCuraRegione`, `aggiornaPanoramica`;
10. `TAPPE`, `apriTappa`, `vaiA`, `preparaPacchetto`, `aggiornaFonte`, `mostra`, `mostraAzioni`, allegato;
11. `controllaGazzetta`, `aggiornaGazzetta`, `pubblicazioneDi`;
12. pubblicazione e `aggiornaPubblicato`;
13. nota della Regione;
14. avvio con i parametri URL; `info.js`.

## 23. Schema mentale da ricordare

```text
HTML                    = struttura, id e attributi ARIA/data
CSS                     = aspetto; lo stato si legge da hidden e aria-*
JavaScript              = stato in variabili, eventi, chiamate API, costruzione del DOM
Program.cs              = le porte HTTP e le validazioni
Access / Studi / Riuso  = elaborazione dei dati
Gazzetta                = avvisi AIFA letti dalle pagine pubbliche
Ollama                  = AI locale, sempre facoltativa, con risposte registrate
Data/                   = dati persistenti, determine, risposte AI e cache
AzioneRegione.Vai       = il filo tra i passi del backend e le tappe del frontend
localStorage            = spunte dei passi
sessionStorage          = area scelta
```

Prima di aggiungere una funzione chiediti sempre:

1. dove vive lo stato: variabile JavaScript, browser o file in `Data/`;
2. quale elemento HTML deve cambiare;
3. quale evento lo fa cambiare;
4. serve una chiamata API, e che cosa restituisce;
5. quale errore va mostrato;
6. cosa succede se Ollama, la rete o la Gazzetta non funzionano.
