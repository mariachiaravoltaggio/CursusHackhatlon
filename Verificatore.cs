using System.Net;
using System.Text.RegularExpressions;

namespace CursusVerify;

public record Richiesta(string? Testo);
public record RichiestaImmagine(string? ImmagineBase64);
public record Farmacia(string Dominio, string Nome, string Comune, string Codice);
public record VoceFarmaco(string Chiave, string Descrizione);
public record Segnale(string Chiave, string Spiegazione);
public record Regole(List<VoceFarmaco> FarmaciConRicetta, List<Segnale> SegnaliTruffa);

/// <summary>Esito: "ok" | "attenzione" | "pericolo". Fonte: "regola" (fatto verificato) | "ai" (letto dal modello).</summary>
public record Controllo(string Esito, string Testo, string Fonte = "regola");

public record Risultato(
    string Semaforo,          // "verde" | "giallo" | "rosso"
    string Titolo,
    string Consiglio,
    string Tipo,              // "sito" | "annuncio"
    string? Dominio,
    List<Controllo> Controlli,
    string? Segnalazione,
    string? TestoLetto = null);

public record SegnaleAi(string Citazione, string Categoria);
public record LetturaAi(List<SegnaleAi> Segnali);

/// <summary>
/// Fa al posto del cittadino i controlli che oggi sono manuali:
/// elenco delle farmacie autorizzate, logo comune, obbligo di ricetta, segnali di truffa.
/// Il rosso nasce solo da fatti verificabili; l'AI legge l'annuncio e aggiunge spiegazioni,
/// ma ogni sua frase deve citare parole realmente presenti nel testo.
/// </summary>
public partial class Verificatore(List<Farmacia> registro, Regole regole, string cartellaSitiSimulati, Ollama ollama)
{
    private const string SchemaLettura = """
        {"type":"object","required":["segnali"],"properties":{"segnali":{"type":"array","items":{
          "type":"object","required":["citazione","categoria"],
          "properties":{"citazione":{"type":"string"},
            "categoria":{"type":"string","enum":["promessa_miracolosa","fretta","prezzo_stracciato","senza_ricetta","pagamento_insolito","vendita_in_privato","falsa_autorita"]}}}}}}
        """;

    private const string IstruzioniLettura =
        "Aiuti i cittadini a riconoscere gli annunci online di farmaci ingannevoli. " +
        "Leggi l'annuncio e segnala SOLO le frasi che rientrano in una di queste categorie:\n" +
        "- promessa_miracolosa: risultati rapidi, facili o garantiti (es. «10 chili in un mese», «senza fatica», «100% naturale»)\n" +
        "- fretta: pressione a decidere subito (es. «solo oggi», «ai primi 50»)\n" +
        "- prezzo_stracciato: sconti enormi o prezzi riservati\n" +
        "- senza_ricetta: farmaci offerti senza ricetta o senza visita\n" +
        "- pagamento_insolito: criptovalute, ricariche, contanti alla consegna\n" +
        "- vendita_in_privato: contatto in chat o messaggi privati\n" +
        "- falsa_autorita: medici, enti o approvazioni citati per sembrare affidabili (es. «approvato dal Ministero», «lo consiglia il dottor Rossi»)\n" +
        "Per ogni segnale: 'citazione' = poche parole copiate ESATTAMENTE dall'annuncio; 'categoria' = una delle categorie.\n" +
        "Nome del prodotto, quantità, formato e un prezzo normale NON sono segnali. " +
        "Se l'annuncio è una normale descrizione di un prodotto, restituisci {\"segnali\":[]}.";

    // Le spiegazioni sono scritte da noi: l'AI sceglie solo la categoria.
    private static readonly Dictionary<string, string> SpiegazioniAi = new()
    {
        ["promessa_miracolosa"] = "promette risultati facili o miracolosi, che nessun farmaco può garantire.",
        ["fretta"] = "ti mette fretta per farti decidere senza pensarci.",
        ["prezzo_stracciato"] = "un prezzo fuori dal normale nasconde spesso un prodotto falso.",
        ["senza_ricetta"] = "offre senza ricetta o senza visita un farmaco che le richiede.",
        ["pagamento_insolito"] = "chiede un pagamento insolito, difficile da contestare.",
        ["vendita_in_privato"] = "sposta la vendita in privato, dove non c'è nessun controllo.",
        ["falsa_autorita"] = "cita medici o enti per sembrare affidabile: una farmacia non fa pubblicità così."
    };

    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?([a-z0-9-]+(?:\.[a-z0-9-]+)+)(?:[/?#]\S*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex RegexIndirizzo();

    // Il logo comune è un'immagine cliccabile: ci interessa dove porta il clic.
    [GeneratedRegex(@"<a\b[^>]*\bhref=""([^""]*)""[^>]*>\s*<img\b[^>]*\bclass=""[^""]*\blogo-comune\b", RegexOptions.IgnoreCase)]
    private static partial Regex RegexLogo();

    [GeneratedRegex(@"[?&]dominio=([a-z0-9.-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RegexDominioScheda();

    [GeneratedRegex(@"<(script|style)\b.*?</\1>|<[^>]+>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex RegexTag();

    public async Task<Risultato> Verifica(string input, CancellationToken ct)
    {
        input = input.Trim();
        var m = RegexIndirizzo().Match(input);
        return m.Success
            ? VerificaSito(m.Groups[1].Value.ToLowerInvariant())
            : await VerificaAnnuncio(input, ct);
    }

    /// <summary>Screenshot di un annuncio: l'AI trascrive il testo, poi valgono gli stessi controlli.</summary>
    public async Task<Risultato?> VerificaImmagine(string immagineBase64, CancellationToken ct)
    {
        var testo = await ollama.LeggiImmagine(immagineBase64, ct);
        if (string.IsNullOrWhiteSpace(testo)) return null;
        var risultato = await VerificaAnnuncio(testo.Trim(), ct);
        return risultato with { TestoLetto = testo.Trim() };
    }

    private Risultato VerificaSito(string dominio)
    {
        var controlli = new List<Controllo>();

        // 1. Il sito è nell'elenco delle farmacie autorizzate?
        var farmacia = registro.Find(f => f.Dominio.Equals(dominio, StringComparison.OrdinalIgnoreCase));
        controlli.Add(farmacia is not null
            ? new("ok", $"Il sito è nell'elenco delle farmacie autorizzate: {farmacia.Nome}, {farmacia.Comune}.")
            : new("pericolo", "Il sito non è nell'elenco delle farmacie autorizzate a vendere online."));

        // Il dominio ha passato la regex: contiene solo lettere, cifre, trattini e punti singoli.
        var pagina = Path.Combine(cartellaSitiSimulati, dominio, "index.html");
        if (!File.Exists(pagina))
        {
            controlli.Add(new("attenzione", "Questa demo legge solo i siti simulati: non abbiamo potuto controllare logo e prodotti."));
            return Componi("sito", dominio, controlli);
        }

        var html = File.ReadAllText(pagina);

        // 2. Il logo comune è autentico? Deve portare alla scheda di QUESTA farmacia.
        var logo = RegexLogo().Match(html);
        if (!logo.Success)
        {
            controlli.Add(new("attenzione", "Sul sito manca il logo comune europeo, obbligatorio per chi vende farmaci online."));
        }
        else
        {
            var scheda = RegexDominioScheda().Match(WebUtility.HtmlDecode(logo.Groups[1].Value));
            var dominioScheda = scheda.Success ? scheda.Groups[1].Value.ToLowerInvariant() : null;
            if (dominioScheda == dominio && farmacia is not null)
            {
                controlli.Add(new("ok", "Il logo comune è autentico: porta alla scheda di questa farmacia."));
            }
            else
            {
                var altra = registro.Find(f => f.Dominio == dominioScheda);
                controlli.Add(new("pericolo", altra is not null
                    ? $"Il logo comune porta alla scheda di un'altra farmacia ({altra.Nome}): è copiato."
                    : "Il logo comune non porta a nessuna scheda dell'elenco: è falso."));
            }
        }

        // 3 e 4. Cosa vende e come lo propone.
        var testo = WebUtility.HtmlDecode(RegexTag().Replace(html, " "));
        ControllaTesto(testo, controlli, soggetto: "Vende");

        return Componi("sito", dominio, controlli);
    }

    private async Task<Risultato> VerificaAnnuncio(string testo, CancellationToken ct)
    {
        var controlli = new List<Controllo>();
        var (conRicetta, chiaviTrovate) = ControllaTesto(testo, controlli, soggetto: "Propone");

        // L'AI legge l'annuncio come farebbe una persona esperta e segnala ciò che le regole non vedono.
        var lettura = await ollama.ChiediJson<LetturaAi>(IstruzioniLettura, testo, SchemaLettura, ct);
        if (lettura?.Segnali is { } segnali)
        {
            var t = testo.ToLowerInvariant();
            var nuovi = segnali
                .Where(s => !string.IsNullOrWhiteSpace(s.Citazione) && SpiegazioniAi.ContainsKey(s.Categoria ?? ""))
                .Select(s => s with { Citazione = s.Citazione.Trim().Trim('"', '«', '»', '.', ' ') })
                // Antidoto alle invenzioni: la citazione deve esistere davvero nell'annuncio.
                // e deve essere breve: una frase intera copiata non spiega niente.
                .Where(s => s.Citazione.Length is >= 4 and <= 60 && t.Contains(s.Citazione.ToLowerInvariant()))
                // Niente doppioni di ciò che le regole hanno già detto.
                .Where(s => !chiaviTrovate.Any(k => s.Citazione.Contains(k, StringComparison.OrdinalIgnoreCase)))
                .DistinctBy(s => s.Citazione.ToLowerInvariant())
                .Take(3);
            foreach (var s in nuovi)
                controlli.Add(new(conRicetta ? "pericolo" : "attenzione", $"«{s.Citazione}»: {SpiegazioniAi[s.Categoria]}", "ai"));
        }

        controlli.Add(new("attenzione", "Dal solo testo non si può sapere chi vende: incolla anche il link del sito."));
        return Componi("annuncio", null, controlli);
    }

    private (bool ConRicetta, List<string> Chiavi) ControllaTesto(string testo, List<Controllo> controlli, string soggetto)
    {
        var t = testo.ToLowerInvariant();

        // Online, in Italia, si possono vendere solo farmaci senza obbligo di ricetta.
        var farmaci = regole.FarmaciConRicetta.Where(f => t.Contains(f.Chiave)).ToList();
        foreach (var descrizione in farmaci.Select(f => f.Descrizione).Distinct())
            controlli.Add(new("pericolo", $"{soggetto} {descrizione}: richiede la ricetta e online non si può vendere."));

        // Poche righe leggibili: i primi due segnali per esteso, gli altri solo contati.
        var segnali = regole.SegnaliTruffa.Where(s => t.Contains(s.Chiave)).ToList();
        var esito = farmaci.Count > 0 ? "pericolo" : "attenzione";
        foreach (var s in segnali.Take(2))
            controlli.Add(new(esito, s.Spiegazione));
        if (segnali.Count > 2)
            controlli.Add(new(esito, segnali.Count == 3
                ? "C'è anche un altro segnale tipico delle truffe."
                : $"Ci sono anche altri {segnali.Count - 2} segnali tipici delle truffe."));

        return (farmaci.Count > 0, [.. farmaci.Select(f => f.Chiave), .. segnali.Select(s => s.Chiave)]);
    }

    private static Risultato Componi(string tipo, string? dominio, List<Controllo> controlli)
    {
        var semaforo = controlli.Any(c => c.Esito == "pericolo") ? "rosso"
                     : controlli.Any(c => c.Esito == "attenzione") ? "giallo"
                     : "verde";

        var (titolo, consiglio) = semaforo switch
        {
            "rosso" => ("Non sicuro · non acquistare",
                        "Non comprare da qui. Se ti serve questo farmaco, parlane con il tuo medico o il tuo farmacista."),
            "giallo" => ("Non possiamo confermare · chiedi prima",
                         "Prima di comprare, mostra questo risultato al tuo farmacista o al tuo medico."),
            _ => ("Sito autorizzato",
                  "Questa farmacia è autorizzata a vendere online i farmaci senza ricetta. Per ogni dubbio sul farmaco, chiedi al farmacista.")
        };

        string? segnalazione = null;
        if (semaforo == "rosso")
        {
            var motivi = string.Join("\n", controlli.Where(c => c.Esito == "pericolo").Select(c => "- " + c.Testo));
            var oggetto = dominio is not null ? $"il sito {dominio}" : "un annuncio online";
            segnalazione =
                $"Segnalo {oggetto} per possibile vendita illegale di farmaci.\n\n" +
                $"Controlli automatici del {DateTime.Now:dd/MM/yyyy}:\n{motivi}\n\n" +
                "Segnalazione preparata con Cursus Verify (demo con dati simulati).";
        }

        return new Risultato(semaforo, titolo, consiglio, tipo, dominio, controlli, segnalazione);
    }
}
