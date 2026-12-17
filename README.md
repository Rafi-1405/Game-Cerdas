# Dead Depths (`DeadDepths`)

**3D Isometric Zombie-Survival Dungeon Crawler** dengan **Multi-Cluster Procedural Content Generation (PCG)**, **Continuous 5-Metric Dynamic Difficulty Adjustment (DDA)**, **Multi-Archetype FSM + NavMesh Game AI**, dan **Machine Learning (Unity ML-Agents PPO `ZombieTacticalBrain.onnx`)** menggunakan **Unity 6 (`6000.6.0f1`) + Universal Render Pipeline (URP)**.

---

## Ringkasan Fitur Utama

1. **Multi-Cluster Procedural World (`WorldGenerator.cs` + `WorldValidator.cs`):**
   - Menghasilkan peta *semi-open-world* `64 × 64` sel (`CellSize = 2.0m`, total `128 × 128m`) dengan **4–6 cluster organik**.
   - Terhubung menggunakan **Prim's Minimum Spanning Tree (MST)** + koridor loop opsional.
   - Cluster `Start` dan `Evacuation` ditempatkan pada jarak terjauh, disertai *abandoned structures*, *supplies crates*, *muddy patches*, *breakable/unbreakable blockers*, dan bingkai hutan prosedural.
   - Divalidasi oleh **BFS Connectivity Validator** (`WorldValidator`) sebelum runtime **NavMesh Baking** (`NavMeshRuntimeBaker`).

2. **3 Archetype Zombie AI — Hybrid FSM + NavMesh + ML-Agents PPO (`ZombieController.cs` + `ZombieTacticalMLAgent.cs`):**
   - **Walker** (`HP 80`, `Speed 3.5 m/s`): *Melee* dengan deteksi LOS & jarak serang `2.0m`; saat `Chase` menggunakan **`ZombieTacticalBrain.onnx`** (`InferenceOnly`) untuk memilih taktik real-time (*Flank Left/Right*, *Strafe-Evade*, *DirectApproach*) di atas `NavMesh.SamplePosition`.
   - **Spitter** (`HP 60`, `Speed 6.2 m/s`): Serangan jarak jauh `10.0m` dengan fase *Preparation (`1.0s`)*, proyektil `SpitterProjectile` (`18 m/s`, `15 dmg`, menghancurkan barikade *breakable*), dan *Recovery (`3.0s`)*. Menggunakan **`ZombieTacticalBrain.onnx`** saat `Chase` **dan** `SpitterPhase.Recovery` (melakukan *kiting* & *strafe-evade* pada kecepatan `0.75x`, tidak lagi diam mematung saat Recovery).
   - **Charger** (`HP 160`, `Speed 2.4 m/s`, skala `1.3x`): Tetap menggunakan FSM telegraph khusus (`9.0m` aktivasi, *TelegraphTracking `3.0s`* + `ChargerTelegraph`, *StepBack `0.5s`*, *Charging `15 m/s`* via `Physics.SphereCastAll`, *Stunned `5.0s`*) agar serangan garis lurusnya adil dan terbaca pemain.
   - **Hybrid ML Control (`[F1]` Debug Mode):** Default **`ML AI: ON`**, dilengkapi tombol toggle real-time **`ML AI: ON / OFF`** serta label taktis cyan `[ML: KITE / FLANK_L / FLANK_R / EVADE / APPROACH]` untuk perbandingan langsung *Hybrid ML vs Classic FSM* (fallback otomatis ke FSM jika dimatikan atau tidak ada titik NavMesh valid).
   - **Shared FSM:** `IdlePatrol` $\leftrightarrow$ `Chase` $\leftrightarrow$ `Attack` $\rightarrow$ `Search` (menuju `LastKnownPlayerPos`) $\rightarrow$ `IdlePatrol` / `Dead`. *(Catatan: `ZombieState.Investigate` dicadangkan sebagai reserved enum — lihat [FINAL_PROJECT_DOCUMENTATION.md](./FINAL_PROJECT_DOCUMENTATION.md)).*
   - **Praktikum 14 Lab (`MLAgents_MoveToTarget.unity`):** Tetap tersedia utuh melalui tombol **`ML-AGENTS LAB (RL)`** di Main Menu (`MoveToTarget_Baseline.onnx` vs `MoveToTarget_Modified.onnx`).

3. **Dynamic Difficulty Adjustment (`PerformanceEvaluator.cs` + `DifficultyController.cs`):**
   - Mengevaluasi performa pemain pada akhir sektor menggunakan **5 metrik berbobot**:
     `Health (30%) + Kills (20%) + Time (15%) + Damage Avoidance (20%) + Resource Efficiency (15%)`.
   - Mengklasifikasikan tingkat kesulitan sektor berikutnya ke `Struggling` ($\le 0.39$), `Balanced` ($\le 0.69$), atau `PerformingWell` ($> 0.69$) untuk mengatur jumlah zombie, komposisi `W/S/C`, kualitas loot, suplai medis, dan jumlah *blocking objects*.

4. **Asset Non-Default, URP Atmosphere & Pooled Audio Feedback:**
   - Menggunakan material PBR `YughuesFreeGroundMaterials` & `YughuesFreeArchitecturalMaterials` (`M_YFGM_Ground01`, `M_YFGM_Dry02`, `M_YFGM_SoilMoss`, `M_YFGM_Clay`, `M_YFAM_BricksWeathered`, `M_YFAM_WoodFlooring`, `M_YFAM_Plywood`, `M_YFAM_GabionWall`, `M_YFAM_Ceiling`, `M_YFAM_TilesConcave`), model animasi `PlayerChar.fbx` & `ZombieChar.fbx` (+ aksesori tulang *Spitter*/*Charger*), item 3D `Medkit`/`Bandage`/`FirstAidKit`, serta `SurvivalSoundLibrary.asset`.
   - Langit malam `NightSky.mat` (URP shader), fog atmosferik, moonlight dingin, Global URP `Volume` (`DeadDepthsVolumeProfile.asset`: ACES Tonemapping, Bloom, Vignette, Color Adjustments), serta kamera **SMAA**.
   - Pohon prosedural terbagi **2 submesh** (batang `M_YFGM_Dry02` + daun `M_YFGM_SoilMoss`), helikopter memiliki child `MainRotor` (`720°/s`) & `TailRotor`, helipad beton `H`, dan `GreenSmokeCanister` memancarkan partikel asap hijau URP.
   - `ObstructionFadeController` mengonversi material URP Opaque penghalang kamera secara sementara ke Transparent (`_Surface = 1`, `renderQueue = 3000`) saat pemain tertutup tembok/pohon, dan memulihkan material asli saat bersih.
   - `AudioManager` upgraded ke **24-voice pooled `AudioSource`** + **`AudioLowPassFilter` wall occlusion**, `SfxCue.Tension` crossfade adaptif, `SfxCue.Heartbeat` (`HP <= 35%`), langkah kaki permukaan (`FootGrass`, `FootWood`, `FootConcrete`, pitch lumpur), serta pengaturan volume tersimpan di `PlayerPrefs`.

5. **Publish-Grade Combat Feel, Dual-Weapon System, uGUI + TMP Interface & Debug Mode (`[F1]`):**
   - **Dual-Weapon System (`Machete` & `M9 Tactical Pistol`, `[Q]` Swap):** Deploy default memegang **Machete** (`MaxHitcount = 2`, busur `135°`, `2.45m`, konsumsi `8` stamina per ayunan dengan *fatigued fallback* `0.65x`, animasi tebasan IK prosedural + *torso twist* + *slash trail*), sementara **Tactical Pistol** (`15` mag + `15` reserve, `[R]` reload `1.35s`, `42 dmg`, `22m` range, *slide kick*, *muzzle flash*, *bullet tracer*, `22m` radius suara tembakan `AlertToNoise` ke `ZombieState.Search`, serta *DryFire* `"NO AMMO"` saat `0/0`) tersimpan di *hip holster*.
   - **Project Zomboid Combat Stance (`Hold RMB`):** Membidik bebas ke arah kursor dengan upper-body & 2-hand `PlayerAimIK`, *Aim Stabilization* cone (`6.0° -> 2.6° -> 0.6°`), **PZ *Aim Outline*** highlight + target ring pada zombie terbidik, ground reticle dinamis, sinar senter `[T]`/`[L]` mengikuti kursor, animasi mundur alami (`AnimSpeedMult = -0.85`), dan *camera look-ahead* ber-deadzone `10%` (maks `3.2m`).
   - **Dual-Action `Shift`:** Ketuk cepat (`< 0.20s` *unscaled*, dapat diatur `0.15–0.25s`) untuk **Dodge** (*Ease-Out* burst, *i-frame*, membatalkan crate & uncrouch), atau tahan (`>= 0.20s`) untuk **Sprint**.
   - **uGUI + TextMesh Pro (`1920×1080`):** Live 3D Main Menu Diorama, Gameplay HUD (ghost-drain HP bar, 3-Slot Quick-Belt `[1][2][3]`, Bottom-Right `WeaponCard` & Reload Progress, Objective `3/3` Supply Intel + `4.0s` Helipad Hold, tabular timer, collapsible Corner Minimap `[M]`), Pause Menu `[ESC]`, Settings Modal, Ranked Evacuation Scoreboard (`S/A/B/C`), serta mode Debug `[F1]` (`DeadDepthsDebugMode`).

---

## Kontrol Pemain

| Input | Aksi |
| :--- | :--- |
| `W / A / S / D` atau `Arrow Keys` | Gerak karakter (orientasi kamera isometrik $45^\circ$) |
| `Hold Right Mouse` | **Combat Aim Stance** (hadap kursor bebas, stabilisasi Pistol, *Aim Outline*, mundur alami) |
| `Q` | **Swap Weapon** (`Machete` Melee $\leftrightarrow$ `M9 Tactical Pistol` Ranged, atau klik WeaponCard HUD) |
| `R` | **Reload Pistol** (`1.35s`, 15-round mag) / Retry cepat saat layar *YOU DIED* |
| `Tap Left Shift` (`< 0.20s`) | **Dodge** (*Ease-Out* dash + *i-frame*; *backstep* bila diam sambil Aim) |
| `Hold Left Shift` (`>= 0.20s`) | **Sprint** (menguras Stamina) |
| `C` | Toggle Crouch Stealth (menurunkan `VisionRange` zombie menjadi `0.65x`) |
| `Left Mouse` / `Space` / `F` | **Attack** (`Machete` 3-Hit Slash Arc `MaxHitcount=2` / `Pistol` Shot `22m` + noise `22m`) |
| `T` / `L` | Toggle **Tactical Flashlight** (dual-beam; bebas bentrok dengan `F`) |
| `Hold E` | Membuka `SuppliesCrate` (`2.0s`, +`1` Supply Intel, `Pistol Ammo`, & item heal/belt) |
| `1` / `2` / `3` | Quick-Use Belt: **Bandage** (`+20 HP`) / **Medkit** (`+50 HP`) / **Adrenaline** (`+40 Stamina` + speed) |
| `M` | Toggle Corner Tactical Minimap |
| `ESC` | Toggle Pause Menu / Tutup Settings |
| `R` | Retry cepat saat layar *YOU DIED* |
| `F1` | Toggle **AI / PCG / DDA Debug Mode** |
| `G` | Toggle **God Mode** (kecepatan tinggi + kebal + *noclip*, khusus pengujian/demo) |

---

## Cara Menjalankan & Menguji

### 1. Menjalankan Game (Standalone / Unity Editor)
- **Windows Standalone:** Jalankan `Builds/DeadDepths.exe`.
- **Unity Editor (`6000.6.0f1`):** Buka folder proyek `Game-Cerdas/`, buka scene `Assets/Scenes/DeadDepths.unity`, lalu tekan **Play**.
- Untuk meregenerasi scene dari skrip editor: menu **`DeadDepths -> Build Main Scene`**.

### 2. Menjalankan Automated Verification (`289` Assertions)
- Di Unity Editor: menu **`DeadDepths -> Run Automated Verification`** (mencakup seluruh `269` test sistem inti + Praktikum 14 + **Test #31 Hybrid ML Tactical Zombie**).
- Atau via Unity CLI Batchmode (pastikan Editor GUI sedang ditutup agar `Temp/UnityLockfile` tidak terkunci):
  ```powershell
  & "C:\_MySpace\Unity\6000.6.0f1\Editor\Unity.exe" -batchmode -quit `
    -projectPath "c:\_MySpace\Tugas Tim\Tugas Tim\Semester 7\Game Cerdas\Game-Cerdas" `
    -executeMethod DeadDepths.Editor.DeadDepthsAutomatedTests.RunVerification `
    -logFile "Logs\batch_tests.log"
  ```

### 3. Build Windows Standalone
- Di Unity Editor: menu **`DeadDepths -> Build Windows Standalone`**.

---

## Dokumentasi Lengkap EAS

Seluruh dokumen perancangan, diagram arsitektur (Slide 71), tabel parameter, 5 skenario pengujian formal, evaluasi keterbatasan, pembagian tugas tim, dan panduan urutan demo live tersedia di:
- **[FINAL_PROJECT_DOCUMENTATION.md](./FINAL_PROJECT_DOCUMENTATION.md)**
- Salinan arsip workspace: `../_dokumentasi/EAS_Final_Project_Dokumentasi.md`
