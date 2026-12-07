# Nur Für Dich

Less & Smarter

Private Desktop-Lernsoftware für die Schweizer Informatik-EFZ-Ausbildung, Fachrichtung Plattformentwicklung. Pro Modul gibt es einen Arbeitsbereich mit Lehrmitteln, Lernzielen, einem freien KI-Chat und dauerhaft gespeichertem Lernstand.

Die Anwendung läuft als eigenständiges Desktop-Programm mit lokaler Datenhaltung. Für KI-Funktionen verbindet sie sich direkt mit der OpenAI-API. Die Auswahl der übermittelten Inhalte und die Prüfung des KI-Budgets liegen bei der Anwendung.

## Starten

Öffne [NurFurDich.exe](release/NurFurDich.exe) auf Windows 10 (ab Version 2004) oder Windows 11, jeweils x64. Die EXE enthält die .NET-Laufzeit. Sie ist für die lokale Entwicklung erstellt und nicht signiert.

1. Wähle **Arbeitsbereich erstellen** und importiere deine Lehrmittel unter **Materialien**.
2. Öffne unter **Lernziele** den Beleg auf der Originalseite. Falls die PDF-Struktur kein automatisch erkanntes Ziel liefert, markiere den genauen Wortlaut im Quellentext und übernimm ihn. Unter **Wiederholen** kannst du lokal üben und deine Antwort selbst bewerten.
3. Unter **Einstellungen** richtest du den KI-Chat ein. Gib deinen OpenAI-API-Schlüssel, die Modell-ID, die Preise je Million Eingabe- und Ausgabe-Tokens sowie dein Monatsbudget in USD ein. Die Weitergabe von Quellenausschnitten und früheren Chatnachrichten sind eigene Einstellungen. [OpenAI-API-Preise](https://openai.com/api/pricing/)
4. Im **Lernchat** sendest du mit **Ctrl+Enter**. Aus einem ausgewählten Lernziel kannst du mit **Antwort bewerten** einen Nachweis im Lernstand speichern. Unter **Arbeitsunterlage** findest du die lokalen Notizen und den getrennten Meta-Chat.

Die App speichert Lehrmittel, Arbeitsbereiche, Lernnachweise und verbrauchte bzw. reservierte Beträge unter `%LOCALAPPDATA%\NurFurDich`. Den API-Schlüssel speichert sie in der Windows-Anmeldeinformationsverwaltung. Über **Einstellungen** kannst du einen Arbeitsbereich als ZIP sichern und in einer separaten Kopie wiederherstellen.

Der PDF-Import verarbeitet vorhandenen Text. Bildbasierte Seiten lassen sich betrachten, benötigen für Textsuche und Extraktion aber eine PDF-Datei mit Textebene.

## Entwickeln

Die Anwendung verwendet C#, WPF und .NET 10. PdfPig extrahiert Text, Windows rendert die Originalseiten, und der Model Gateway verwendet die OpenAI Responses API. Der Release-Selbsttest prüft ein lokal angegebenes Test-PDF, die Quellenzuordnung, die API mit simulierten Streaming-Antworten, die Budgetprüfung, die lokale Speicherung und die Wiederherstellung. [OpenAI Responses API](https://developers.openai.com/api/reference/resources/responses/methods/create)

```powershell
dotnet publish app/NurFurDich.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o release
```

## Arbeitsdateien und Veröffentlichung

Lehrmittel, fremde Designreferenzen, Testexporte und Entwürfe gehören in den lokalen Ordner workplace/. Git ignoriert diesen Ordner. API-Schlüssel gehören in die Windows-Anmeldeinformationsverwaltung.

Zum öffentlichen Stand gehören der Programmcode, eigene oder zur Weitergabe freigegebene Inhalte sowie die Lizenzhinweise der Bibliotheken. Verwende für öffentliche Tests selbst erstellte Beispiele. Prüfe vor dem Push in GitHub Desktop die Dateien im Commit. Dokumentiere für freigegebene fremde Inhalte die Quelle und Lizenz.
