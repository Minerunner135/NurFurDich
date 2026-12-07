# AGENTS.md

## Verbindliche Veröffentlichungsregel

Lies diese Datei vor jeder Änderung. Der Ordner `workplace/` ist ein lokaler Arbeitsbereich. Lege dort fremde Lehrmittel, PDFs, Designreferenzen, Screenshots, Testexporte, Entwürfe und Dateien mit personenbezogenen Angaben ab. Lege den Ordner bei Bedarf an und prüfe, dass `/workplace/` in `.gitignore` steht.

- Halte alle Inhalte aus `workplace/` aus Commits, Pushes, Release-Archiven, EXE-Dateien, Screenshots für die Veröffentlichung und automatisch erzeugten Testdaten heraus. Verwende niemals `git add -f` für diesen Ordner.
- In das öffentliche Projekt gehören Programmcode, Projektdokumentation, selbst erstellte Testdaten und Materialien, deren Weitergabe ausdrücklich freigegeben ist. Bei fremden Inhalten dokumentiere Herkunft, Lizenz und erforderliche Namensnennung. Bei unklarer Freigabe bleibt die Datei in `workplace/`.
- Verwende für öffentliche Beispiele synthetische Daten. API-Schlüssel gehören in die Anmeldeinformationsverwaltung. Prüfe auch Dateinamen, Dokumentmetadaten und sichtbare Inhalte von Bildern.
- Prüfe vor einem Commit oder einer Veröffentlichung die vorgemerkte Dateiliste und den vorgesehenen Release-Inhalt. Prüfe mit `git ls-files -- workplace`, ob Git bereits Dateien aus dem Arbeitsordner verfolgt. Bei Treffern halte den Commit oder die Veröffentlichung an und kläre die Fundstelle. Die Ignore-Regel wirkt nur für Dateien, die Git noch nicht verfolgt.
- Bei einer neuen Veröffentlichung aus einem alten Arbeitsordner starte mit einem frischen Git-Verlauf und kopiere nur einzeln geprüfte Dateien. Behandle den alten `.git`-Ordner, lokale Build-Caches und Testexporte als Arbeitsmaterial.
