# `data.tables`: eine Mat-App bietet ihre Daten an

Version 1. Eine App, die diese Schnittstelle hat, lässt sich in MatBi unter **Datenquellen → Mat-App verbinden** anschließen. MatBi kennt keine App beim Namen: Tabellen, Beziehungen,
Kennzahlen und Dashboards kommen aus der App selbst. Die Schnittstelle liest nur. Sie braucht kein MatOS und kein MatIdentity.

Umgesetzt in MatBi: `MatBi.Core/Data/AppContract.cs` (die Formen und ihre Prüfung), `MatBi.Infrastructure/Loading/MatAppClient.cs`, `AppRows.cs`, `Sources/AppSourceService.cs`.
Ein kleines Beispiel für die Seite der App ist `tests/MatBi.Tests/Support/FakeMatApp.cs`, ein echtes ist MatBill (`Api/DataApi.cs`).

## Wo sie liegt

Alles liegt unter `/api/provides/data.tables`, wie jede Schnittstelle zwischen Mat-Apps. Antworten sind JSON in UTF-8, Namen in camelCase. Eine Antwort ist höchstens 32 MB groß.
Weiterleitungen folgt MatBi nicht.

| | | Zugang |
|---|---|---|
| `GET /info` | wer die App ist und welche Versionen sie spricht | offen |
| `POST /device/start` | bittet um eine Freigabe | offen, begrenzt |
| `POST /device/poll` | fragt, ob sie erteilt ist | der `deviceCode` |
| `GET /v1/schema` | Tabellen, Beziehungen, Vorschläge | Token |
| `GET /v1/tables/{name}/rows` | Zeilen, seitenweise | Token |
| `DELETE /v1/access` | gibt die Freigabe zurück | Token |

`/info` antwortet zum Beispiel `{"contract":"data.tables","versions":[1],"app":{"id":"matbill","name":"MatBill","version":"0.1.108"}}`. Fehlt in `versions` die Version, die MatBi braucht, sagt
MatBi das und tut sonst nichts. **Felder dazu** sind keine neue Version, MatBi überliest sie. Eine neue Version ist nur nötig, wenn sich etwas ändert, das es schon gibt.

## Freigabe

Wie bei einem Fernseher, dem man ein Konto zeigt (RFC 8628). In MatBi wird nie ein Passwort der anderen App eingegeben.

1. MatBi sendet `{"client":"matbi","deviceName":"bi.example.com #3 · Vertrieb"}`. Der Name ist die Verbindung: Wer mit demselben Namen noch einmal freigibt, ersetzt die alte Freigabe.
2. Die App antwortet `{"deviceCode","userCode":"ABCD-EFGH","verificationUrl","interval":5,"expiresIn":600}`. MatBi zeigt den Code und den Link.
3. Eine angemeldete Person öffnet den Link in der App, vergleicht den Code und gibt frei. Die App sagt dabei, **was** gelesen werden darf.
4. MatBi fragt alle `interval` Sekunden mit `{"deviceCode"}`: `428` heißt warten, `400` mit `error: "access_denied"` abgelehnt, `400` sonst abgelaufen, `200` bringt `{"token","accountName"}`, einmal.

Das Token gilt nur für diese Schnittstelle, nicht für andere Schnittstellen der App. Es reicht so weit wie die Rechte der Person, die freigegeben hat. Die App beendet es, sobald jemand es dort
widerruft oder die Person ihre Rechte oder ihr Konto verliert: ab dann `401`. MatBi bewahrt es verschlüsselt auf (Data Protection, wie ein Datenbankpasswort) und gibt es zurück, wenn die Datenquelle
gelöscht wird. Token stehen immer in `Authorization: Bearer …`, nie in einer Adresse.

## Schema

`GET /v1/schema`, mit `Accept-Language: de` oder `en` für alles, was Menschen lesen.

```json
{
  "version": 1,
  "app": { "id": "matbill", "name": "MatBill", "version": "0.1.108" },
  "account": "Ada Admin",
  "tables": [
    { "name": "invoices", "label": "Rechnungen", "description": "Eine Zeile je Rechnung", "key": "id", "columns": [
      { "name": "id", "label": "Id", "type": "whole", "hidden": true },
      { "name": "customerId", "label": "Kunde Id", "type": "whole", "hidden": true },
      { "name": "date", "label": "Datum", "type": "date" },
      { "name": "net", "label": "Netto", "type": "decimal" },
      { "name": "issued", "label": "Gestellt", "type": "yesno" } ] },
    { "name": "invoiceLines", "label": "Positionen", "key": "id", "replaceBy": "invoiceId", "columns": [ "…" ] }
  ],
  "relationships": [ { "from": "invoices.customerId", "to": "customers.id" } ],
  "measures": [
    { "id": "revenue", "name": "Umsatz", "description": "…", "kind": "sum", "table": "invoices", "column": "net", "only": { "column": "issued", "values": ["true"] }, "format": "money", "currency": "EUR" } ],
  "dashboards": [ { "id": "revenue", "name": "Umsatz", "description": "…", "filters": ["invoices.date"], "tiles": [
    { "kind": "number", "title": "Umsatz in diesem Jahr", "measures": ["revenue"], "period": "thisYear", "periodColumn": "invoices.date", "compare": "previousYear" } ] } ]
}
```

- `name` ist für die Maschine und ändert sich nie: Buchstaben, Ziffern, Unterstrich. `label` ist für Menschen und darf sich ändern.
- `type`: `text`, `whole`, `decimal`, `date`, `datetime`, `yesno`.
- `key` ist die Spalte, deren Wert nur einmal vorkommt. `replaceBy` (sonst `key`) sagt, was zusammen ersetzt wird, siehe unten.
- `hidden` blendet eine Spalte beim ersten Laden aus. Das ist für Nummern, die nur Tabellen verbinden. Verstecken ist kein Schutz: **Was nicht gelesen werden darf, steht nicht im Schema.**
- Was die Person nicht sehen darf, fehlt ganz, mit allem, was davon abhängt.
- Beziehungen gehen von vielen zu einem; das Ziel ist der `key` der anderen Tabelle.
- Kennzahlen: `sum`, `count`, `distinct`, `average`, `min`, `max`, oder `ratio` mit `of` und `to`. `only` lässt bei `sum` und `count` nur bestimmte Zeilen zählen. `format`: `money`, `number`, `percent`.
- Kacheln: `kind` ist `number`, `bar`, `line`, `combo`, `ring`, `table`, `pivot`, `heat`, `scatter` oder `gauge`; `rows` und `split` sind `{"column","step"}` mit `step` = `day`, `week`, `month`, `quarter`, `year`;
  dazu `lines`, `only` (`[{"column","values"}]`), `period` + `periodColumn` (`thisMonth`, `thisYear`, `last12Months` …), `compare` (`previousYear`, `previousPeriod`), `trend`, `top`, `lying`, `stacked`, `wanted`.
  Ein Dashboard nennt nur Kennzahlen und Spalten aus demselben Schema.

Das alles sind **Vorschläge**. In MatBi entsteht erst etwas, wenn eine Person es ankreuzt, und dann über dieselben Dienste wie alles von Hand Gemachte.

## Zeilen

`GET /v1/tables/{name}/rows?take=1000&since=…&cursor=…`

```json
{ "columns": ["id","customerId","date","net","issued"],
  "rows": [[17,3,"2026-12-24","1234.56",true]],
  "gone": [12],
  "next": "…", "state": "…", "total": 4711, "full": false }
```

- **Beträge** (`decimal`) stehen als Text mit Punkt: `"1234.56"`. Nie als Zahl, damit unterwegs keine Gleitkommazahl daraus wird. Tage `2026-12-31`, Zeitpunkte ISO 8601 in UTC, sonst JSON.
- `take` ist ein Wunsch, höchstens 1000. `next` führt zur nächsten Seite, ohne `next` war es die letzte. MatBi gibt `next` unverändert als `cursor` zurück.
- **Ohne `since`** kommen alle Zeilen, geordnet nach einer Nummer, die sich nie ändert. So fehlt nichts und nichts kommt doppelt, auch wenn dazwischen jemand arbeitet.
- **`state`** steht auf der ersten Seite und meint den Augenblick, in dem sie gelesen wurde, mit etwas Vorsprung (MatBill: 30 Sekunden) für Buchungen, die gerade laufen. MatBi merkt es sich mit den Zeilen
  und fragt beim nächsten Mal mit `since=<state>`.
- **Mit `since`** kommen nur Zeilen, die seitdem neu oder anders sind, geordnet nach (Zeitpunkt, Nummer) bis zu einer festen Obergrenze, die im Cursor steht. Eine Zeile zu viel schadet nicht, eine zu wenig schon.
- **`gone`** sind Werte von `replaceBy`, von denen nichts mehr da ist. MatBi löscht alle Zeilen, deren `replaceBy`-Wert in `rows` oder `gone` steht, und fügt dann `rows` ein. Deshalb ist `replaceBy` bei
  Positionen die Nummer der Rechnung: Ändert sich eine, kommen alle ihre Positionen noch einmal.
- **`total`** auf der letzten Seite: So viele Zeilen hat die Tabelle jetzt. Stimmt das nicht mit dem Bestand in MatBi überein, lädt MatBi im selben Lauf alles neu. So fällt auch eine Löschung auf, von der die App nichts
  mehr weiß.
- **`full: true`**: Es kommen alle Zeilen, obwohl nach Änderungen gefragt war, weil die App mit `since` nichts anfangen kann. Dann ersetzt MatBi die Tabelle.
- Haben sich Spalten geändert, lädt MatBi von selbst alles neu. Einmal in der Woche tut es das auch ohne Anlass, denn eine zurückgespielte Sicherung der App sieht man den Änderungen nicht an.
- Texte kommen in der Sprache der Person, die verbunden hat (`Accept-Language`), immer in derselben.

Kommt ein `key` doppelt oder dieselbe Seite zweimal, bricht MatBi ab und behält die alten Zeilen. Bei `429` und `503` wartet MatBi (`Retry-After`) und versucht es noch einmal.

## Was die App weglässt

Bankverbindungen, Steuernummern, freie Notizen, Passwörter und Schlüssel, technische Spalten. Entwürfe und stornierte Belege kommen mit, aber klar gekennzeichnet, damit niemand sie aus Versehen mitzählt.

## Adressen

Die Adresse der App gibt eine Person ein, die im Arbeitsbereich bearbeiten darf. MatBi prüft sie beim Verbinden wie bei jeder Web-Quelle: nie eine Link-Local-Adresse, und der eigene Rechner nur, wenn ein Administrator
**Verwaltung → System → Quellen auf diesem Server erlauben** eingeschaltet hat.

## Passt das für die nächste App?

MatBiz wird gerade neu gebaut und hat die Schnittstelle noch nicht. Sie passt, wenn eine App je Tabelle eine unveränderliche Nummer und einen Zeitpunkt der letzten Änderung hat; mehr braucht der Vertrag nicht. Mehrere Firmen
in einer App sind entweder eine Spalte oder je Firma eine eigene Freigabe.
