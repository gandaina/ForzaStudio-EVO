# Piano: via XNA, eseguibile a 64 bit, .NET moderno

Obiettivo: ForzaStudioEVO gira come processo **x64**, senza XNA 3.1 né DLL native a 32 bit,
su **.NET 10 (LTS, supporto fino a nov 2028)** con WinForms.

Regola generale: ogni fase si chiude con build verde + test manuali sui casi della sezione "Verifica".
Fino alla fase 6 l'exe resta x86 su .NET 4.8: si cambia una cosa alla volta.

---

## Stato di partenza (rilevato 2026-12-11)

| Dipendenza | Bitness | Uso | Destino |
|---|---|---|---|
| Microsoft.Xna.Framework 3.1 (GAC_32) | x86 | matematica (~70 file), rendering (~2000 righe) | sostituita (fasi 1, 4) |
| xcompress.dll | x86 | LZX in `XMemLzx`, `ZipFile` → `ForzaZip`, `DlcPackage` | sostituita da LZX C# (fase 2) |
| xds.dll | x86 | `ForzaTexture.LoadBix`, fallback `LoadXds` | sostituita da decoder C# (fase 3) |
| xdevkit.dll | x86 | nessun riferimento nel codice | eliminata |
| bundler.exe / unbundler.exe | x86 | processi esterni | restano (processo separato) |
| texconv.exe | x64 | processo esterno | resta |
| winsqlite3.dll, user32, winmm, dwmapi, shell32, rstrtmgr, uxtheme | di sistema | P/Invoke con `IntPtr` | ok a 64 bit |
| Be.Windows.Forms.HexBox | managed | hex view | da verificare su .NET 10 (fase 5) |

Progetto: csproj vecchio stile (VS2012), 319 `Compile Include`, `AllowUnsafeBlocks`, resx WinForms.
SDK installato: solo .NET 9.0.304 → serve installare **SDK .NET 10** (e VS 2026 / VS 2022 17.14+).

---

## Fase 0 — Preparazione
- [ ] Mettere il progetto sotto git (oggi non lo è) e fare un commit di partenza.
- [ ] Raccogliere un **set di file di test** fisso: zip FM3/FM4/FH1/FH2, DLC, carbin, bix/xds di vari formati.
- [ ] Script di regressione "golden": per ogni file di test salva output attuali (zip decompressi, PNG delle texture, dump vertici carbin) con l'exe attuale. Ogni fase confronta contro questi.
- [ ] Togliere `xdevkit.dll` da `!ForzaStudio release` e dalla documentazione.

## Fase 0b — Misure di partenza (baseline prestazioni)
Con l'exe attuale (x86, .NET 4.8, XNA), sugli stessi file del set di test, annotare in `docs/BENCHMARK_X64.md`:
- [ ] Tempo apertura zip auto (FM3, FM4, FH1, FH2) e decompressione LZX (MB/s).
- [ ] Tempo compressione LZX (MB/s) e dimensione output.
- [ ] Tempo apertura e parsing carbin; tempo decodifica texture bix/xds.
- [ ] Viewport: FPS / tempo per frame con un'auto, con gizmo attivo, in mesh edit.
- [ ] Memoria massima del processo sui casi più pesanti (ed eventuali OutOfMemory).
- [ ] Ripetere le stesse misure a fine fasi 2, 3, 4, 6.

## Origine delle DLL native e come le usiamo
- `xcompress.dll` = `xcompress32` (wrapper VS2008 di terzi) attorno alla libreria xcompress del **Microsoft XDK**, linkata statica.
- `xds.dll` = DLL dell'autore del ForzaStudio originale, basata su XGraphics/D3DX dell'XDK.
- **Non si copia il loro codice**: contiene codice proprietario Microsoft; la decompilazione di codice nativo ottimizzato è comunque poco utile.
- Si **riscrive da specifiche pubbliche** (LZX: specifica Microsoft CAB/LZX, libmspack; untiling Xbox 360 e DXT: algoritmi noti, `XdsTexture` esistente).
- Le DLL restano **oracolo di confronto** finché l'exe è x86: test byte-per-byte (LZX) e pixel-per-pixel (texture).
- Ghidra solo come **riferimento** per dettagli non coperti dalle specifiche (es. framing a blocchi XMem, parametri default).

## Fase 1 — Layer matematico proprio (exe ancora x86 / 4.8)
Namespace `ForzaStudio.Numerics` con struct **stesso nome e stessa API usata** di XNA, così basta cambiare gli `using`.
- [ ] Inventario esatto di membri XNA usati (metodi statici, operatori, campi) fuori dai file di rendering.
- [ ] `Vector2`, `Vector3`, `Vector4` (operatori, `Dot`, `Cross`, `Normalize`, `Transform`, `TransformNormal`, `Lerp`, `Min/Max`).
- [ ] `Matrix` (layout row-major XNA: `M11..M44`, `CreateRotationX/Y/Z`, `CreateTranslation`, `CreateScale`, `CreateFromQuaternion`, `Invert`, `Transpose`, `CreateLookAt`, `CreatePerspectiveFieldOfView`, `Decompose` se usato).
- [ ] `Quaternion` (`CreateFromAxisAngle`, `CreateFromRotationMatrix`, `Concatenate`, `Negate`, `Slerp` se usato).
- [ ] `BoundingBox`, `Color` (RGBA, `PackedValue`, costanti usate), `Rectangle`/`Point` se usati.
- [ ] `PackedVector`: solo i tipi letti/scritti nei carbin (half, normalized short/byte, ecc.), bit-esatti.
- [ ] Test unitari: confronto numerico contro XNA (finché c'è) su valori casuali, tolleranza 1e-5; packed vector confronto **bit a bit**.
- [ ] Sostituzione `using Microsoft.Xna.Framework*` nei file non di rendering; `Input.Keys` → `System.Windows.Forms.Keys`.
- [ ] Ai confini col rendering (finché esiste XNA) conversioni esplicite `ToXna()` / `FromXna()` in un solo file.

## Fase 2 — LZX in C# (via xcompress.dll)
Formato: XMem LZX (codec 1, parametri di default: window 128 KB, partition 512 KB), framing a blocchi XMem.
- [ ] **Decoder**: porting LZX (riferimento libmspack `lzxd`) + framing XMem (header di blocco 0xFF / dimensioni big-endian).
- [ ] Test decoder: tutti i file del set golden decompressi identici a xcompress.
- [ ] **Encoder v1**: stream valido con blocchi *uncompressed* (semplice, robusto, file più grandi).
- [ ] **Encoder v2**: blocchi *verbatim* con match finder (hash chain) + alberi di Huffman → dimensioni vicine all'originale.
- [ ] Test encoder: round-trip col nostro decoder **e** con xcompress (decomprimere il nostro output con la DLL finché c'è); prova in gioco/Xenia di uno zip e di un DLC ricompressi.
- [ ] Sostituire le chiamate in `XMemLzx.cs` e `ZipFile.cs`; rimuovere i `DllImport("xcompress.dll")`.

## Fase 3 — Texture in C# (via xds.dll)
- [ ] Inventario dei formati D3D che passano da `LoadBix` / fallback `LoadXds` (log dei `format` incontrati nel set di test).
- [ ] Decoder DXT1/DXT3/DXT5/DXN(ATI2)/A8R8G8B8/ecc. + untiling Xbox 360 + endian swap; riusare quanto già in `XdsTexture` e il lavoro miptail BIX.
- [ ] Confronto PNG contro output di xds.dll sul set golden.
- [ ] Rimuovere i `DllImport("xds.dll")` e il fallback.

## Fase 4 — Rendering su Direct3D 11 (Vortice.Windows)
File coinvolti: `RenderScene`, `ForzaMesh`, `EnvReflection`, `ShaderLook`, `ShaderViewport`, `PartPreviewControl`, più i `Draw` sparsi (gizmo, collision, exhaust, camera…).
- [ ] Piccola astrazione interna (`IRenderDevice`: buffer, texture, shader, draw) così i form non vedono D3D direttamente.
- [ ] Swap chain su `Control.Handle` WinForms, gestione resize / device lost (sostituisce `ResetGraphicsDevice`).
- [ ] Vertex layout per `ForzaVertex` e `VertexPositionColor`.
- [ ] Shader HLSL che rimpiazza `BasicEffect` (luce direzionale ×3, texture, vertex color, alpha) + `EnvReflection` + `ShaderLook`.
- [ ] Linee/primitive utente (gizmo, bounding box, wireframe) al posto di `DrawUserPrimitives`.
- [ ] Texture upload da `Bitmap` / dati DXT.
- [ ] Picking: verificare che `ClickPick` usi solo matematica (unproject) e non il device.
- [ ] Confronto visivo con screenshot dell'exe attuale sulle stesse auto/camere.
- [ ] Rimuovere ogni riferimento a XNA e le conversioni `ToXna()` della fase 1.

## Fase 5 — Migrazione a .NET 10
- [ ] Convertire il csproj in formato SDK (`Microsoft.NET.Sdk`, `<UseWindowsForms>true</UseWindowsForms>`, `<TargetFramework>net10.0-windows</TargetFramework>`).
- [ ] `app.config` → verificare cosa contiene; impostazioni spostate o rimosse.
- [ ] `AssemblyInfo.cs` vs attributi generati (`GenerateAssemblyInfo=false` o pulizia).
- [ ] Resx/Designer: rigenerare `Properties/Resources`, controllare i form con resx.
- [ ] `Microsoft.VisualBasic.FileIO` (cestino): ok su .NET 10, verificare.
- [ ] `AppDomain.CurrentDomain` (18 usi): controllare che siano solo `BaseDirectory` / eventi supportati.
- [ ] `Be.Windows.Forms.HexBox`: provare la DLL attuale, altrimenti pacchetto NuGet aggiornato.
- [ ] High DPI: `ApplicationHighDpiMode` e verifica layout dei form.

## Fase 6 — Passaggio a x64
- [ ] `<PlatformTarget>x64</PlatformTarget>` (o `RuntimeIdentifier win-x64`), rimuovere il controllo GAC XNA dal csproj.
- [ ] Cercare assunzioni sulla dimensione dei puntatori (`int` usati come handle, `sizeof`, struct per P/Invoke — es. `XmaPlayer` `WAVEHDR`, `XeniaGuard` rstrtmgr).
- [ ] Pubblicazione: framework-dependent o self-contained (`dotnet publish -r win-x64`), aggiornare la cartella `dist`.
- [ ] Aggiornare README (sezione Build), THIRD-PARTY-NOTICES (via XNA/xcompress/xds, + Vortice), `!ForzaStudio release`.

---

## Verifica (ogni fase)
- Apertura e salvataggio zip auto FM3, FM4, FH1, FH2 → binario identico o accettato dal gioco.
- Installazione DLC tramite wizard.
- Anteprima texture bix/xds (tutti i formati del set).
- Viewport 3D: caricamento auto, camere, gizmo di spostamento, edit mesh, UV view, collision.
- CarPort FM2 → FM3/FM4 su un'auto di riferimento.

## Aspettative sulle prestazioni
- Salto vero: **memoria** (x64, niente limite ~2-3 GB).
- .NET 10: parsing/zip/carbin tipicamente 1,5-3×, di più riscrivendo i punti caldi con `Span<T>`/SIMD.
- Viewport D3D11: il guadagno dipende soprattutto da buffer persistenti e meno lavoro CPU per frame, non dall'API in sé.
- LZX in C#: inizialmente può essere più lento del nativo; obiettivo vicino al nativo dopo ottimizzazione.
- Verifica tramite le misure della fase 0b.

## Rischi / punti aperti
- Encoder LZX: dimensioni dei file con v1; compatibilità del gioco con blocchi uncompressed da verificare presto (fase 2, prima di v2).
- Convenzioni matrici e handedness: differenze sottili si vedono solo nel rendering → test unitari della fase 1 contro XNA.
- Formati texture rari passati oggi solo da xds.dll.
- Ordine fasi 4/5: si può anche migrare a .NET 10 x86 **prima** del rendering, se XNA 3.1 funziona sotto .NET 10 (probabile di no: va verificato, altrimenti l'ordine resta questo).
