# Werkzeuge für MatAi (`ai.tools`)

MatAis Chat und Automationen fragen MatBi nach Kennzahlen. MatBi ist dafür ein MCP-Server unter `/mcp` (Streamable HTTP, ohne Sitzung). Umgesetzt in `MatBi.Web/Platform/MatAiTools.cs`,
`MatBi.Infrastructure/Ai/ToolService.cs` und `Accounts/ToolLinkService.cs`.

## Verbinden

Die Verbindung ist die Fähigkeit `ai.tools` des Plattform-Vertrags. MatOS stellt sie her, sonst trägt ein Administrator Adresse und Schlüssel aus MatAi unter **Verbindungen** ein
(`MAT_AI_TOOLS_URL`, `MAT_AI_TOOLS_KEY`). Danach gibt ein Administrator von MatAi die Werkzeuge von MatBi einem Agenten. Ohne Verbindung antwortet `/mcp` jedem mit `401`, auch mit einem Cookie von MatBi.

## Wer fragt

Der Schlüssel sagt nur, dass MatAi fragt. Für wen, steht in zwei Kopfzeilen, die MatAi nur an verbundene Apps schickt:

| Kopfzeile | Inhalt |
|---|---|
| `X-Mat-Person-Subject` | die Person bei MatIdentity. Ist ihr Konto in MatBi mit MatIdentity verknüpft, muss niemand etwas tun. |
| `X-Mat-Person` | die Nummer der Person in MatAi. Sie zählt nur, wenn die Person ihr Konto verbunden hat. |

Ohne MatIdentity verbindet man sein Konto einmal: **Konto → MatAi → Verbinden** zeigt einen Code (zehn Minuten, einmal gültig, MatBi behält nur den Hash), den man im Chat nennt. Die Verbindung hängt am
Schlüssel; mit einem neuen Schlüssel ist sie weg. Die E-Mail-Adresse zählt nicht, denn in MatAi kann jeder seine eigene ändern. Sagt MatAi nicht, wer fragt, oder kennt MatBi die Person nicht, gibt es keine Antwort,
auch keine Namen von Kennzahlen. Eine Automation fragt als ihr Besitzer. Hat eine Mail oder WhatsApp-Nachricht sie ausgelöst, nennt MatAi niemanden.

## Werkzeuge

| Werkzeug | Was es tut |
|---|---|
| `list_measures(workspace?)` | freigegebene Kennzahlen je Arbeitsbereich, bei einem Arbeitsbereich auch die Spalten zum Aufteilen und Filtern |
| `query_measures(workspace, measures, by?, filters?, period?, compare?, sort?, limit?)` | rechnet. Höchstens zwei Spalten in `by`, höchstens 200 Zeilen |
| `connect_account(code)` | verbindet das Konto. MatAi fragt die Person vorher |

`query_measures` nimmt Nummern aus `list_measures`, nie Namen und nie SQL. Die Anfrage geht durch denselben `QueryService` wie jede Kachel, also mit den Rechten auf Zeilen, ohne versteckte Spalten. Die Antwort
enthält, was gerechnet wurde (`calculated`, `measures` mit Beschreibung, `period`), die genauen Werte und wie MatBi sie schreibt, die Summe, einen Hinweis, wenn die Person nicht alle Zeilen sehen darf, und den Link
auf „Auswerten“. Fehlt etwas, kommt ein Satz und nie 0.

## Was hinausgeht

- Nur Kennzahlen, die jemand mit Bearbeitungsrecht mit **Für MatAi freigeben** freigegeben hat. Am Anfang ist keine frei.
- Nur aus Arbeitsbereichen, deren Schalter **KI darf Werte sehen** an ist. Sonst nennt MatBi die Kennzahlen, aber keine Zahl.
- Es gelten dieselben Grenzen wie für die anderen KI-Funktionen (je Minute und je Tag und Person) und derselbe Schalter. Jede Frage steht im Protokoll der KI, mit Person, Werkzeug und Umfang, ohne Inhalt.
