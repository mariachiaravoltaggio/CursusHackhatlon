using System.Text;
using System.Text.RegularExpressions;

namespace CursusVerify;

/// <summary>I dati istituzionali di una Regione: si compilano una volta e valgono per ogni atto.</summary>
public record Anagrafica(string? Ufficio, string? Destinatari, string? Farmacie, string? Acquisti, string? Sistema, string? Firma, string? Origine = null);
public record RichiestaBozza(string? Regione, string? Origine, Anagrafica? Anagrafica, string? Determina, string? Cura = null);
public record RichiestaAnticipo(string? Cura);
public record Bozza(string Regione, string Origine, string Testo, List<string> DaDecidere, int CampiAnagrafica, List<string> Schema, List<string> InAttesa);

/// <summary>
/// La nota regionale che recepisce una determina AIFA ha sempre la stessa struttura.
/// Cursus la produce in due modi: da zero, dallo schema standard e dai dati della determina,
/// oppure partendo dall'atto della Regione più veloce. In entrambi i casi l'anagrafica della Regione
/// entra da sola e restano tra parentesi quadre solo le decisioni che spettano alla Regione.
/// </summary>
public partial class Riuso(IWebHostEnvironment ambiente)
{
    public static readonly List<string> SchemaStandard =
        ["Intestazione", "Protocollo", "Destinatari", "Oggetto", "Riferimento alla determina", "Dati del farmaco", "Decisioni della Regione", "Firma"];

    // Segnaposto comuni ai due punti di partenza.
    private const string SUfficio = "[direzione e ufficio competenti]";
    private const string SDestinatari = "[aziende sanitarie e ospedaliere della Regione]";
    private const string SFarmacie = "[associazioni regionali delle farmacie]";
    private const string SAcquisti = "[centrale acquisti regionale]";
    private const string SSistema = "[indicare come sarà aggiornato il sistema regionale di prescrizione]";
    private const string SFirma = "[firma]";
    private const string Attesa = "si completa alla pubblicazione";
    private const string SCanale = "[scegliere tra convenzionata, distribuzione per conto, distribuzione diretta]";
    private const string SCentri = "[indicare i centri e gli specialisti individuati dalla Regione]";

    // Parti proprie della Lombardia nell'atto modello, marcate a mano (il modello AI locale non le individua in modo affidabile).
    private static readonly (string Trova, string Metti)[] Locali =
    [
        (@"Regione Lombardia - Giunta", "Regione {0}"),
        (@"DIREZIONE GENERALE WELFARE\s*\n\s*FARMACEUTICA E DISPOSITIVI MEDICI", SUfficio),
        (@"Protocollo G1\.2025\.0008329 del 25/02/2025", "Protocollo [numero] del [data]"),
        (@"AI DIRETTORI GENERALI ATS\s*\n\s*AI DIRETTORI GENERALI ASST\s*\n\s*AI DIRETTORI GENERALI FONDAZIONI IRCCS DI DIRITTO PUBBLICO", "AI DIRETTORI GENERALI DI " + SDestinatari),
        (@"FEDERFARMA LOMBARDIA\s*\n\s*ASSOFARM LOMBARDIA\s*\n\s*FARMACIE UNITE", SFarmacie),
        (@"ARIA - Agenzia Regionale per l'Innovazione e gli Acquisti SPA", SAcquisti),
        (@"sarà anche aggiornata la scheda di prescrizione web su PTonline", SSistema),
        (@"in prima istanza si individua il canale distributivo delle farmacie in convenzionata, al fine di stabilire il fabbisogno mensile a livello regionale per la distribuzione per conto in farmacia",
         "canale distributivo: " + SCanale),
        (@"i servizi di diabetologia già identificati per la prescrizione dei medicinali di cui alla nota AIFA 100\. Si confermano i medici specialisti delle UO di diabetologia, cardiologia, endocrinologia, medicina interna, nefrologia e la medicina del territorio\.",
         SCentri),
        (@"\r?\n- È possibile l'utilizzo del piano terapeutico cartaceo fino ad aggiornamento della piattaforma PT online\.", ""),
        (@"Il Dirigente", SFirma)
    ];

    [GeneratedRegex(@"\[([^\]\n]{3,160})\]")]
    private static partial Regex RxSegnaposto();
    [GeneratedRegex(@"\b(Lombardia|ATS|ASST|ARIA|PTonline|PT online|G1\.2025)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RxResiduiLocali();
    [GeneratedRegex(@"Determina n\.\s*([0-9A-Z-]+/\d{4})", RegexOptions.IgnoreCase)]
    private static partial Regex RxNumeroDetermina();
    [GeneratedRegex(@"Serie generale n\.\s*(\d+) del ([0-9]{1,2} \w+ \d{4})", RegexOptions.IgnoreCase)]
    private static partial Regex RxGazzetta();

    private string Modello => File.ReadAllText(Path.Combine(ambiente.ContentRootPath, "Data", "atto-modello.txt"));

    /// <summary>Da zero: lo schema standard riempito con i dati letti nella determina.</summary>
    public Bozza DaSchema(string regione, Scheda scheda, string determina, Anagrafica? anagrafica, bool anticipata = false)
    {
        var d = scheda.Dati;
        var numero = RxNumeroDetermina().Match(determina) is { Success: true } n ? " n. " + n.Groups[1].Value : "";
        var gazzetta = RxGazzetta().Match(determina) is { Success: true } g
            ? $"sulla Gazzetta Ufficiale n. {g.Groups[1].Value} del {g.Groups[2].Value}" : "in Gazzetta Ufficiale";

        var sb = new StringBuilder();
        sb.AppendLine($"Regione {regione}");
        sb.AppendLine(SUfficio);
        sb.AppendLine();
        sb.AppendLine("Protocollo [numero] del [data]");
        sb.AppendLine();
        sb.AppendLine("AI DIRETTORI GENERALI DI " + SDestinatari);
        sb.AppendLine(SFarmacie);
        sb.AppendLine("AIFA - Agenzia Italiana del Farmaco");
        sb.AppendLine(SAcquisti);
        sb.AppendLine();
        sb.AppendLine($"Oggetto: Medicinale a base di {d.PrincipioAttivo} - indicazioni regionali");
        sb.AppendLine();
        sb.AppendLine(anticipata
            ? $"Si informa che AIFA ha disposto la rimborsabilità del medicinale a base di {d.PrincipioAttivo} con determina [numero e data della determina: {Attesa}], di cui è stato dato avviso [estremi della Gazzetta Ufficiale: {Attesa}], per l'indicazione:"
            : $"Si informa che {gazzetta} è stata pubblicata la determina AIFA{numero}, che dispone la rimborsabilità del medicinale a base di {d.PrincipioAttivo} per l'indicazione:");
        sb.AppendLine($"\"{d.Indicazione.TrimEnd('.')}.\"");
        sb.AppendLine();
        sb.AppendLine("Si evidenzia:");
        sb.AppendLine($"- Classe di rimborsabilità: {d.ClasseRimborso}{(scheda.Pht ? " (PHT)" : "")};");
        sb.AppendLine($"- regime di fornitura: {d.RegimeFornitura};");
        if (scheda.NotaAifa is not null) sb.AppendLine($"- la prescrizione a carico del SSN segue la Nota AIFA {scheda.NotaAifa};");
        if (scheda.RegistroAifa) sb.AppendLine("- è prevista la compilazione del registro di monitoraggio AIFA;");
        if (scheda.PianoTerapeutico) sb.AppendLine($"- è previsto il piano terapeutico{(scheda.DurataPiano is null ? "" : $" ({scheda.DurataPiano})")};");
        if (scheda.Innovativo) sb.AppendLine("- al medicinale è riconosciuta l'innovatività: è disponibile da subito, anche prima dell'aggiornamento del prontuario regionale;");
        sb.AppendLine($"- {SSistema};");
        // Il canale è una scelta della Regione solo per i farmaci in PHT; negli altri casi lo fissa la determina.
        sb.AppendLine(scheda.Pht ? $"- canale distributivo: {SCanale};"
            : d.RegimeFornitura.Contains("OSP") ? "- distribuzione: tramite le farmacie ospedaliere dei centri autorizzati (uso esclusivamente ospedaliero);"
            : "- distribuzione: nelle farmacie convenzionate, con ricetta del Servizio sanitario;");
        sb.AppendLine($"- Centri autorizzati alla prescrizione: {SCentri}.");
        sb.AppendLine();
        sb.AppendLine("Cordiali saluti");
        sb.Append(SFirma);

        return Chiudi(regione, "schema", sb.ToString(), anagrafica);
    }

    /// <summary>Dall'atto più veloce: i dati del farmaco restano identici, le parti locali diventano segnaposto.</summary>
    public Bozza DaAtto(string regione, Anagrafica? anagrafica)
    {
        var testo = Modello;
        foreach (var (trova, metti) in Locali)
            testo = Regex.Replace(testo, trova, string.Format(metti, regione));
        testo = RxResiduiLocali().Replace(testo, "[da adattare]");
        return Chiudi(regione, "atto", testo.TrimEnd(), anagrafica);
    }

    /// <summary>Inserisce l'anagrafica della Regione ed elenca ciò che resta da decidere.</summary>
    private static Bozza Chiudi(string regione, string origine, string testo, Anagrafica? a)
    {
        var compilati = 0;
        void Metti(string segnaposto, string? valore)
        {
            if (string.IsNullOrWhiteSpace(valore) || !testo.Contains(segnaposto)) return;
            testo = testo.Replace(segnaposto, valore.Trim());
            compilati++;
        }
        Metti(SUfficio, a?.Ufficio);
        Metti(SDestinatari, a?.Destinatari);
        Metti(SFarmacie, a?.Farmacie);
        Metti(SAcquisti, a?.Acquisti);
        Metti(SSistema, a?.Sistema);
        Metti(SFirma, a?.Firma);

        var daDecidere = RxSegnaposto().Matches(testo).Select(m => m.Groups[1].Value.Trim())
            .Where(s => s is not ("numero" or "data") && !s.Contains(Attesa))   // il protocollo lo assegna il sistema alla firma
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var inAttesa = RxSegnaposto().Matches(testo).Select(m => m.Groups[1].Value.Trim()).Where(s => s.Contains(Attesa)).Distinct().ToList();
        return new Bozza(regione, origine, testo, daDecidere, compilati, SchemaStandard, inAttesa);
    }
}
