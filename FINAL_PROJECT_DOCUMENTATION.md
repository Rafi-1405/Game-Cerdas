# Dokumentasi Resmi Final Project / EAS: **Dead Depths**

**Mata Kuliah:** Game Cerdas (Pertemuan 15 — Standar Rubrik Slide 63, 70–73, 82, & 83)  
**Engine:** Unity `6000.6.0f1` (Universal Render Pipeline / URP)  
**Branch Repository:** `Tugas_Akhir`  
**Build Standalone:** `Builds/DeadDepths.exe` (`productName: DeadDepths`)  
**Scene Utama:** `Assets/Scenes/DeadDepths.unity`

---

## 1. Identitas & Pembagian Tugas Kelompok *(Slide 63 / 70)*

> **Catatan Pengisian:** Silakan lengkapi kolom **Nama Lengkap** dan **NIM / NRP** sebelum pengumpulan / presentasi EAS.

| Peran (Slide 63) | Nama Lengkap | NIM / NRP | Tanggung Jawab Teknis di `DeadDepths` | Modul Kode Utama |
| :--- | :--- | :--- | :--- | :--- |
| **Role 1 — Gameplay, Player & Audio/Visual Feedback Lead** | *[Isi Nama Anggota 1]* | *[Isi NRP 1]* | Kontrol isometrik, Stamina, Punch & Occlusion, Crate interaction, HUD/Scoreboard, URP Obstruction Fade, AudioManager, Animasi tanpa Root-Motion drift | `DeadDepthsPlayerController.cs`, `IsometricCameraController.cs`, `ObstructionFadeController.cs`, `SuppliesCrate.cs`, `ExtractionHelicopter.cs`, `AudioManager.cs`, `DeadDepthsHUD.cs`, `CompletionScreenUI.cs` |
| **Role 2 — Enemy AI, Navigation & Debug Inspector Lead** | *[Isi Nama Anggota 2]* | *[Isi NRP 2]* | Perception (FOV + Raycast LOS), Memory (`LastKnownPlayerPos`), Shared FSM + Sub-state (Walker, Spitter, Charger), Projectile & Telegraph, NavMesh + Physics override, `[F1]` AI Debug Mode & State Change Log | `ZombieController.cs`, `ZombieArchetype.cs`, `SpitterProjectile.cs`, `ChargerTelegraph.cs`, `DeadDepthsDebugMode.cs` |
| **Role 3 — PCG, DDA, Build Pipeline & QA Lead** | *[Isi Nama Anggota 3]* | *[Isi NRP 3]* | Multi-Cluster PCG + Prim's MST + BFS Validator, Procedural Geometry (2-submesh tree, crate, mud, helicopter & rotor), Runtime NavMesh Baking, 5-Metric DDA, Scene Builder & Automated Tests, Dokumentasi | `WorldGenerator.cs`, `WorldValidator.cs`, `ProceduralGeometry.cs`, `PCGData.cs`, `NavMeshRuntimeBaker.cs`, `PerformanceEvaluator.cs`, `PlayerPerformanceTracker.cs`, `DifficultyController.cs`, `GameManager.cs`, `DeadDepthsSceneBuilder.cs`, `DeadDepthsAutomatedTests.cs` |

---

## 2. Konsep Game & *Vertical Slice Scope* *(Slide 70)*

### 2.1 Konsep Game
**Dead Depths** adalah game **3D Isometric Zombie-Survival Dungeon Crawler** yang berlatar kawasan hutan terbengkalai dengan struktur kabin rusak, area berlumpur, dan titik evakuasi helikopter. Pemain harus menavigasi peta semi-open-world yang dibangun secara prosedural setiap sektor, membuka *Supplies Crate* untuk memulihkan HP dan mengumpulkan skor, menghadapi tiga arketipe zombie dengan perilaku taktis berbeda (**Walker**, **Spitter**, **Charger**), serta mencapai helikopter evakuasi di zona aman terjauh.

### 2.2 *Vertical Slice Scope*
Fokus pengembangan pada tahap *vertical slice* (EAS) mencakup **sistem inti kecerdasan buatan dan generasi prosedural terintegrasi** tanpa ekspansi UI/polishing non-esensial:
- **Termasuk dalam scope:**
  - Gameplay inti 3D isometrik (gerak, sprint/stamina, *tap-dodge* i-frames, crouch, **Machete** 3-hit IK slash + **M9 Tactical Pistol** 15+15 *Hold RMB Aim Stance*, crate looting, mud slow, death & retry, helicopter extraction `3/3` Intel + `4.0s` hold).
  - 3 arketipe zombie berbasis Shared FSM + sub-fase unik, persepsi FOV + Line-of-Sight, memori posisi terakhir pemain (*LKP*), serta navigasi NavMesh + physics charge override.
  - Multi-cluster PCG berbasis Prim's MST + BFS connectivity validator + runtime NavMesh baking.
  - DDA 5-metrik untuk adaptasi komposisi zombie, suplai medis, kualitas loot, dan jumlah penghalang antar-sektor.
  - Mode Debug `[F1]` lengkap (status FSM, target aktif, `[PATROL DEST]`, `[SEARCH TARGET]`, *AI State Change Log*, FOV/LOS/NavMesh path overlay, minimap grid PCG, dan parameter DDA aktif).
  - Asset PBR non-default (`Yughues` materials, FBX karakter beranimasi, library SFX, partikel asap hijau URP, serta URP *see-through* kamera).
- **Di luar scope *vertical slice* (sengaja ditunda):**
  - Health bar mengambang di atas kepala zombie pada gameplay normal (digantikan inspeksi `[F1]` Debug Mode, *Aim Outline*, & hit flash), sistem inventori multi-senjata/crafting ekstensif (dibatasi ke *dual loadout* `Machete` + `Tactical Pistol` & 3-slot Quick-Belt), serta sistem penjadwalan *wave* khusus di luar patroli/guard PCG.

---

## 3. *Gameplay Loop* *(Slide 70)*

```mermaid
flowchart LR
    A([Start Sector N]) --> B[DDA Evaluates Prev Sector<br/>Struggling / Balanced / PerformingWell]
    B --> C[PCG Multi-Cluster + Prim MST<br/>+ BFS Validator + NavMesh Bake]
    C --> D[Spawn Player di Start Cluster<br/>& Spawn Zombie W/S/C]
    D --> E[Explore & Loot<br/>Buka SuppliesCrate + Hindari MudPatch]
    E --> F[AI Combat<br/>Walker / Spitter / Charger + Break Barricade]
    F --> G{Player HP <= 0?}
    G -- Ya --> H[YOU DIED Overlay<br/>Retry / R -> Reset Score & Sector 1]
    G -- Tidak --> I{Masuk SafeZone &<br/>Helicopter Cabin?}
    I -- Belum --> E
    I -- Ya --> J[Evacuation Scoreboard<br/>+Bonus & Evaluasi 5-Metrik DDA]
    J --> K{Pilihan Pemain}
    K -- Continue Run --> A
    K -- New Run / Reset --> H
```

---

## 4. Penjelasan Teknik AI, PCG, DDA & Asset Feedback *(Slide 70–71)*

### 4.1 Game AI Zombie (`ZombieController.cs`, `ZombieArchetype.cs`)
Setiap zombie menggunakan arsitektur **Perception $\rightarrow$ Memory $\rightarrow$ Shared FSM $\rightarrow$ Archetype Action**:
1. **Perception (`CanSeePlayer` & `HasUnobstructedLineOfSightToPlayer`):**
   - Mengecek jarak (`VisionRange = 16.0m`), sudut pandang (`VisionAngle = 110°`, setengah sudut `55°` dari arah hadap zombie), dan raycast `Physics.RaycastAll` dari mata zombie (`+1.4m`) ke dada pemain (`+1.0m`) dengan `QueryTriggerInteraction.Ignore`.
   - Raycast mengabaikan sesama zombie dan objek trigger (seperti `MuddyPatch`) sehingga zombie dapat mendeteksi di area lumpur, namun tetap terhalang oleh `StructureWall`, `TreeBoundary`, dan `BlockingObject`.
2. **Memory (`lastKnownPlayerPos`):**
   - Saat melihat pemain, posisi pemain terus diperbarui ke `lastKnownPlayerPos`.
   - Jika LOS hilang selama $> 4.0\text{s}$ pada state `Chase`, zombie masuk ke state `Search` dan bergerak menuju `lastKnownPlayerPos`. Jika tidak menemukan pemain hingga $5.0\text{s}$ (atau $2.0\text{s}$ setelah tiba di LKP), zombie kembali ke `IdlePatrol`.
3. **Shared FSM & Archetype Sub-States:**
   - **`IdlePatrol`:** Memilih titik acak dalam `PatrolRadius (8.0m)` di sekitar posisi spawn yang valid di NavMesh, dengan kecepatan patroli dibatasi `min(BaseMoveSpeed * 0.45, 1.25 m/s)`.
   - **`Chase`:** Mengejar `playerTarget.position` via `NavMeshAgent`. *Walker* hanya butuh jarak `<= 2.0m` dan LOS langsung untuk masuk `Attack`; *Spitter* dan *Charger* juga memeriksa `HasLineOfSightToPlayer`.
   - **`Attack`:**
     - **Walker:** Berhenti bergerak, menghadap pemain, animasi `Attack`, lalu melakukan *melee hit check* setelah `MeleeHitDelay = 0.35s` (`18 dmg`, cooldown `1.4s`).
     - **Spitter:** Sub-fase `Preparation (1.0s)` $\rightarrow$ mengunci posisi dada pemain dan menembakkan `SpitterProjectile` (`18 m/s`, `15 dmg`, menghancurkan `Breakable_Barricade`) $\rightarrow$ `Recovery (3.0s)` $\rightarrow$ `Chase`.
     - **Charger:** Sub-fase `TelegraphTracking (3.0s)` menampilkan garis merah `ChargerTelegraph` (`12m`) sambil melacak arah pemain $\rightarrow$ mengunci `lockedChargeDirection` $\rightarrow$ `StepBack (0.5s)` mundur ancang-ancang $\rightarrow$ `Charging (15 m/s)` menonaktifkan `NavMeshAgent` dan meluncur dengan `Physics.SphereCastAll` (`radius 0.5m`); jika menabrak pemain (`35 dmg`), barikade (*breakable* rusak), tembok, atau pohon $\rightarrow$ `Stunned (5.0s)` disertai *camera shake* & SFX $\rightarrow$ re-warp NavMesh dan kembali ke `Chase`.
   - **`Search`:** Menuju `lastKnownPlayerPos` dengan kecepatan `0.80 × BaseMoveSpeed`.
   - **`Dead`:** Mematikan `NavMeshAgent` & collider, memicu animasi `Dead`, mencatat kill ke `PlayerPerformanceTracker` & `GameManager`, dan menghancurkan objek setelah `3.0s`.
   - **State Log (`StateChangeLog`):** Setiap transisi di `TransitionToState` dan `Die()` dicatat ke ring-buffer berkapasitas 10 entri (`Time`, `Archetype`, `FromState -> ToState`, `Reason`) untuk ditampilkan pada Debug Mode `[F1]`.

### 4.2 Procedural Content Generation (`WorldGenerator.cs`, `WorldValidator.cs`, `ProceduralGeometry.cs`)
1. **Grid & Cluster Generation:**
   - Grid `64 × 64` sel (`CellSize = 2.0m`, peta `128 × 128m`), seluruh sel diawali sebagai `CellType.TreeBoundary`.
   - Menghasilkan **4–6 cluster organik** (*rejection sampling* dengan jarak aman antar-pusat cluster, fallback distribusi melingkar deterministik) menggunakan perturbasi harmonik $\sin/\cos$.
2. **Prim's MST & Loop Corridor:**
   - Menghubungkan seluruh cluster dengan **Prim's Minimum Spanning Tree** (`CorridorHalfWidth = 1`, lebar koridor `3 sel = 6m`), ditambah `ExtraLoopCorridors = 1` jika cluster $\ge 4$.
3. **Start & Evacuation Assignment:**
   - Memilih 1 cluster `Start` acak dan menetapkan cluster dengan jarak Euclidean terjauh sebagai cluster `Evacuation`.
4. **Terrain, Structures & Blockers:**
   - Menempatkan `ddaProfile.MudPatchCount` `MuddyPatch` (`3..8` kontinu sesuai indeks $D$, radius `2–4` sel) di cluster non-start dengan *Fourier contour* prosedural dan normal mengarah `+Y`.
   - Menempatkan hingga `4` `AbandonedStructure` (`5–7 × 5–7` sel) dengan pintu menghadap pusat cluster dan berisi `SuppliesCrate` (minimal `3` crate dijamin lewat fallback).
   - Menempatkan `ddaProfile.BlockingObjectsCount` (`20` netral di semua tier) penghalang (`65%` `Breakable_Barricade`, `35%` `Unbreakable_Pillar`) hanya pada sel yang memiliki $\ge 6$ tetangga terbuka agar koridor dan pintu kabin tidak pernah tersumbat.
5. **BFS Connectivity Validator & Runtime NavMesh:**
   - `WorldValidator.ValidateConnectivity` menjalankan BFS dari `PlayerStart` untuk memastikan `ExtractionZone`, seluruh pintu struktur, dan seluruh `SuppliesCrate` dapat dijangkau tanpa menembus `TreeBoundary`/`StructureWall` (dengan fallback pemotongan koridor langsung jika gagal).
   - `NavMeshRuntimeBaker.BuildNavMesh()` membangun NavMesh pada seluruh `PhysicsColliders`.

### 4.3 Dynamic Difficulty Adjustment Kontinu (`PlayerPerformanceTracker.cs`, `PerformanceEvaluator.cs`, `DifficultyController.cs`)
Setiap kali pemain menyelesaikan sektor via helikopter (tanpa cheat/debug seperti God Mode atau `Warp -> Evac`), skor performa $P \in [0, 1]$ dihitung dengan formula berbobot bebas *healing paradox* dan ramah *stealth*:
$$P = 0.30\,S_{\text{health}} + 0.20\,S_{\text{kill}} + 0.15\,S_{\text{time}} + 0.20\,S_{\text{damage}} + 0.15\,S_{\text{resource}}$$
- $S_{\text{health}} = \text{clamp}_{0..1}(\text{clamp}(\text{CurrentHealth} - \text{TotalHpHealed}, 0, \text{MaxHealth}) / \text{MaxHealth})$ *(Unassisted Health Retention)*
- $S_{\text{kill}} = \text{clamp}_{0..1}(\text{ZombiesKilled} / \text{ZombiesEncountered})$ jika `ZombiesEncountered > 0`, atau `1.0` jika stealth murni (`ZombiesEncountered == 0`, didaftarkan tepat 1x per zombie via `RegisterEncounteredZombie()` saat `Chase`/`Attack`/`TakeDamage`)
- $S_{\text{time}} = \text{clamp}_{0..1}((85 + 12 \cdot \text{Level}) / \max(1, \text{ElapsedLevelTime}))$
- $S_{\text{damage}} = \text{clamp}_{0..1}(1 - \text{DamageReceived} / (75 + 10 \cdot \text{Level}))$
- $S_{\text{resource}} = \text{clamp}_{0..1}(1 - \text{ResourcesConsumed} / 3.0)$ *(khusus item heal medis, bukan Adrenaline)*

Skor $P$ tidak langsung melompati profil secara kaku, melainkan menggerakkan **Continuous Difficulty Index** $D \in [0, 1]$ menggunakan **Exponential Moving Average (EMA)** dengan $\alpha = 0.45$ dan batas perubahan $\pm 0.25$ per sektor:
$$D_{t+1} = \text{clamp}_{0..1}\big(D_t + \text{clamp}(\alpha \cdot (P - D_t),\ -0.25,\ +0.25)\big)$$

- **Warm-Up Awal (`D = 0.20`):** Setiap *Deploy / New Run* dimulai di `D = 0.20` (`~9` zombie: `8 Walker, 1 Spitter, 0 Charger`) dengan jarak spawn minimum `13m` (`6.5` sel, fallback `10m`) dan distribusi patroli jalur awal (`13–28m` dari Start) agar peta langsung terasa hidup namun tetap ramah.
- **Interpolasi Kontinu (`BuildInterpolatedProfile(D)`):** Seluruh parameter disekalakan mulus dari `D = 0.00` hingga `D = 1.00`:
  - `TotalZombies`: `5..26` ekor (`Round(Lerp(5, 26, D))`), `Charger` baru aktif saat `D >= 0.30` (`0%` di bawah `0.30`, lalu `8%..26%`).
  - `SpitterProportion`: `8%..32%`, `ObjectiveGuardRatio`: `20%..60%`, `MudPatchCount`: `3..8`, `HealingSuppliesCount`: `4..1`, `LootQualityFactor`: `0.80..0.25` (menentukan `Pistol Ammo` crate `6–9` butir dan peluang bonus `Adrenaline`).
- **Hysteresis & Death Decay:** Label tier `CurrentTier` memakai pita *hysteresis* `0.06` (`Struggling < 0.34..0.40`, `Balanced`, `PerformingWell >= 0.62..0.68`) untuk mencegah osilasi label. Jika pemain gugur dan menekan **Retry**, `Death Decay` menurunkan `D` sebesar `-0.15` (`0.20 -> 0.05`, `9 -> 6` zombie) sekaligus mengaktifkan bantuan suplai awal Sektor 1 (`2 Bandage, 1 Medkit`, reserve ammo `17`).

Item medis dari `SuppliesCrate` (`Medkit = 50 HP`, `Bandage = 20 HP`) masuk ke **Quick-Belt** secara default, dan hanya memicu *auto-heal* langsung jika HP pemain kritis (`< 50%`) atau slot belt item tersebut sudah penuh.

### 4.4 Asset Non-Default, URP See-Through & Audio Feedback
- **Material PBR Yughues:**
  - Tanah: `M_YFGM_Ground01.mat` | Lumpur: `M_YFGM_Clay.mat` | Dinding Kabin: `M_YFAM_BricksWeathered.mat` | Peti Suplai: `M_YFAM_WoodFlooring.mat`
  - Pohon 2-Submesh: Submesh 0 Batang (`M_YFGM_Dry02.mat`) + Submesh 1 Dedaunan (`M_YFGM_SoilMoss.mat`)
  - Penghalang: `Breakable_Barricade` (`M_YFAM_Plywood.mat`) vs `Unbreakable_Pillar` (`M_YFAM_GabionWall.mat`)
  - Helikopter & Rotor: `M_YFAM_Ceiling.mat` (dengan child `MainRotor` berputar `720°/s`)
- **Suar Asap Hijau URP (`GreenSmokeCanister`):** `ParticleSystem` vertikal (`ParticleSystemScalingMode.Shape`) dengan material URP Transparent (`Universal Render Pipeline/Particles/Unlit`, `_Surface = 1`, `renderQueue = 3000`) dan tekstur kabut Gaussian prosedural.
- **URP See-Through (`ObstructionFadeController.cs`):** Melakukan `SphereCastAll` (`radius 0.6m`) dari kamera ke pemain (melewati `ParticleSystemRenderer`/`LineRenderer`); mengkloning material URP Opaque penghalang menjadi instance *Transparent* (`_Surface = 1`, `_Blend = 0`, `SrcAlpha/OneMinusSrcAlpha`, `_ZWrite = 0`, `_SURFACE_TYPE_TRANSPARENT`, `renderQueue = 3000`) saat alpha $< 1.0$, lalu mengembalikan `OriginalSharedMaterials` saat alpha kembali `1.0` dan membersihkan material transien pada `OnDestroy()`.
- **Audio Feedback (`AudioManager.cs` & `DeadDepthsPlayerController.cs`):** Memutar ambient loop `SfxCue.Wind` pada `Start()`, langkah kaki `SfxCue.FootGrass` saat bergerak di tanah, serta SFX tempur/interaksi dari `SurvivalSoundLibrary.asset`.

### 4.5 Pilar Ke-4: Hybrid FSM + NavMesh + ML Tactical Combat Brain (`ZombieTacticalMLAgent.cs`, `ZombieTacticalBrain.onnx`)
Untuk melengkapi **FSM + NavMesh**, **PCG**, dan **Continuous DDA**, *DeadDepths* mengintegrasikan model **Reinforcement Learning PPO (`Unity ML-Agents 4.2.0` + `Unity.InferenceEngine 2.6.1`)** secara langsung pada gameplay inti:
1. **Desain Hybrid Aman di Map PCG:**
   - **FSM + NavMesh** tetap menangani patroli (`IdlePatrol`), pencarian (`Search`), LOS, *noise aggro*, dan pathfinding anti-nyangkut.
   - **Model PPO (`Assets/MLAgents/Models/ZombieTacticalBrain.onnx`, `BehaviorType = InferenceOnly`)** bertindak sebagai *tactical waypoint advisor* berkeputusan diskrit (`0.25s` per keputusan hanya saat tempur aktif) yang diproyeksikan ke titik NavMesh valid via `NavMesh.SamplePosition(..., 2.5f)` dengan fallback berlapis ke FSM.
2. **Cakupan Arketipe & Toggle Live (`[F1]`):**
   - **Walker:** Menggunakan ML saat state `Chase` (flanking kiri/kanan agar tidak berbaris lurus ke kerucut Machete, menyebar dari rekan, dan *strafe-evade* dari bidikan Pistol).
   - **Spitter:** Menggunakan ML saat `Chase` **dan** `SpitterPhase.Recovery` (`0.75x` speed) sehingga aktif melakukan *kiting* menjauhi Machete dan menghindari garis bidik Pistol selama masa *recovery* `3.0s`, serta diberi jeda *kite* hingga `1.8s` jika pemain menyerbu `< 4.5m`.
   - **Charger:** Sengaja tetap memakai FSM telegraph khusus (`TelegraphTracking -> StepBack -> Charging -> Stunned`) agar serangan garis lurusnya tetap adil dan mudah dibaca pemain.
   - **Default `ML AI: ON`:** Dapat dinyalakan/dimatikan secara instan melalui tombol **`ML AI: ON / OFF`** di panel `[F1]` Debug Mode, lengkap dengan label taktis cyan `[ML: APPROACH / FLANK_L / FLANK_R / KITE / EVADE]` di atas kepala zombie.
3. **Ruang Observasi (`10` Vector Observations) & Ruang Aksi (`5` Discrete Actions):**
   - Observasi (*zero train-serve skew* melalui `ZombieTacticalMLAgent.BuildObservationInput`): `normDistToPlayer` (`/16m`), `playerAimDot`, `playerAimSide`, `playerIsAiming`, `playerWeaponIsPistol`, `archetypeId` (`0.0`/`0.5`/`1.0`), `zombieHealthRatio`, `isInCooldownOrRecovery`, `nearestAllySide` (`6m`), dan `navClearanceBias` (probe `NavMesh.Raycast` kiri/kanan `3.5m`).
   - Aksi diskrit: `0 = DirectApproach`, `1 = FlankLeft`, `2 = FlankRight`, `3 = RetreatKite`, `4 = StrafeEvade`.
4. **Pelatihan PPO & Benchmark Kuantitatif (100 Episode Berpasangan):**
   - Dilatih secara *headless* pada scene simulasi 9 arena paralel / 18 agent dengan variasi halangan koridor & *decoupled aiming* (`Assets/Scenes/MLAgents_ZombieTacticsTraining.unity`, config `MLAgentsConfig/zombie_tactical_ppo.yaml`, `850.000` steps via `mlagents==1.1.0`). Kurva *Mean Reward* meningkat konsisten dari **`-1.044`** (25k steps) $\rightarrow$ **`-0.778`** (200k) $\rightarrow$ **`-0.663`** (400k) $\rightarrow$ **`-0.568`** (600k) $\rightarrow$ **`-0.244`** (725k) $\rightarrow$ puncak **`-0.083`** (850k).
   - Evaluasi kuantitatif *paired-seed* (`100` episode per mode, `Builds/ZombieTacticsTrainer/ZombieTacticsTrainer.exe --tactics-eval --eval-episodes=100`):

| Metrik Evaluasi (100 Paired Episodes) | Classic FSM (`ML OFF`) | Hybrid ML (`ZombieTacticalBrain.onnx`) | Perubahan |
| :--- | :---: | :---: | :---: |
| **Combined Avg Episode Reward** | `0.910` | **`1.794`** | **+97.1%** |
| **Walker Avg Episode Reward** | `0.402` | **`0.668`** | **+66.2%** |
| **Spitter Avg Episode Reward** | `1.417` | **`2.920`** | **+106.1%** |
| **Walker Flanking Melee Hit Rate** | `20.7%` (`169/818`) | **`44.4%`** (`331/746`) | **+23.7 pp (>2.1×)** |
| **Walker Deaths (100 ep)** | `832` | **`666`** | **-20.0%** |
| **Spitter Deaths (100 ep)** | `302` | **`188`** | **-37.7%** |
| **Spitter Safe-Range Ratio (`>= 5.5m`)** | `65.5%` | **`84.1%`** | **+18.6 pp** |
| **Spitter Avg Distance / Recovery Dist** | `7.08m` / `7.07m` | **`8.81m`** / **`8.44m`** | **+1.73m / +1.37m** |
| **Pistol Aim-Line Avoidance Rate** | `47.6%` | **`52.3%`** | **+4.7 pp** |
| **Total Pistol Hits Taken** | `1,141` | **`1,020`** | **-10.6%** |
| **Total Machete Hits Taken** | `1,690` | **`1,131`** | **-33.1%** |

   - Distribusi aksi model menunjukkan diferensiasi perilaku non-kolaps dan keseimbangan manuver kiri/kanan antar arketipe:
     - **Walker:** `FLANK_R 57.5% | FLANK_L 22.7% | APPROACH 10.8% | KITE 7.2% | EVADE 1.8%`
     - **Spitter:** `FLANK_R 36.0% | FLANK_L 27.2% | APPROACH 19.6% | KITE 15.6% | EVADE 1.6%` (laju `KITE` Spitter >2.1× Walker).

---

## 5. Diagram Arsitektur Wajib *(Pertemuan 15 — Slide 71)*

### 5.1 Arsitektur Alur Enemy AI
```mermaid
flowchart TB
    subgraph Perception["1. Perception Layer"]
        P1[Cek Jarak <= VisionRange 16m] --> P2[Cek Sudut FOV <= 110 deg]
        P2 --> P3[Physics.RaycastAll LOS<br/>Ignore Triggers & Sesama Zombie]
    end

    subgraph Memory["2. Memory & Target Tracking"]
        M1[(lastKnownPlayerPos)]
        M2[(currentPatrolTarget)]
        M3[State Timer &<br/>Lose-LOS Timeout 4.0s]
    end

    subgraph FSM["3. Shared FSM (ZombieController)"]
        S0([IdlePatrol<br/>Tgt: Patrol]) -->|HasLOS / Damaged| S1([Chase<br/>Tgt: Player])
        S1 -->|Lost LOS > 4s| S2([Search<br/>Tgt: LKP])
        S2 -->|Reacquire LOS| S1
        S2 -->|Timeout 5s / Reached 2s| S0
        S1 -->|In AttackRange + LOS| S3([Attack<br/>Tgt: Player])
        S3 -->|Out of Range / Recovery / Stun End| S1
        S0 & S1 & S2 & S3 -->|HP <= 0| S4([Dead<br/>Tgt: None])
    end

    subgraph SubStates["4. Archetype Execution"]
        A1[Walker: Melee 18 dmg / 0.35s delay]
        A2[Spitter: Prep 1.0s -> Projectile 18m/s -> Recov 3.0s]
        A3[Charger: Telegraph 3.0s -> StepBack 0.5s -> SphereCast Charge 15m/s -> Stun 5.0s]
    end

    subgraph Output["5. Navigation, Feedback & Debug"]
        O1[NavMeshAgent / Transform Charge]
        O2[Animator Speed/Attack/Dead<br/>applyRootMotion = false]
        O3[AudioManager SFX + Hit Flash]
        O4[StateChangeLog Ring Buffer<br/>& F1 Debug Overlay]
    end

    Perception --> FSM
    Memory <--> FSM
    S3 --> SubStates
    FSM --> Output
    SubStates --> Output
```

### 5.2 Loop Integrasi DDA–PCG
```mermaid
flowchart TB
    GM[GameManager<br/>StartLevel / CompleteLevel / RetryRun] -->|CurrentLevel & Profile| WG[WorldGenerator]
    
    subgraph PCG["Procedural Content Generation Pipeline"]
        WG --> G1[64x64 Forest Grid +<br/>4-6 Organic Clusters]
        G1 --> G2[Prim's MST Corridors +<br/>Loop Corridor]
        G2 --> G3[Assign Farthest Start &<br/>Evacuation Cluster]
        G3 --> G4[MudPatches + Cabins +<br/>SuppliesCrates + DDA Blockers]
        G4 --> G5{WorldValidator<br/>BFS Connectivity}
        G5 -- Invalid --> G6[Carve Fallback Corridor] --> G5
        G5 -- Valid --> G7[Spawn 2-Submesh Trees, Heli+Rotor,<br/>GreenSmoke & NavMeshRuntimeBaker]
        G7 --> G8[Spawn Player & Zombie Horde<br/>sesuai Proporsi W/S/C DDA]
    end

    G8 --> PLAY[Gameplay Sektor Aktif]
    PLAY -->|Track Damage, Kills,<br/>Time, HP, Heals| PPT[PlayerPerformanceTracker]
    PLAY -->|Masuk Helicopter Cabin| GM
    GM -->|Evaluasi Sektor| PE[PerformanceEvaluator<br/>5 Weighted Metrics -> Score 0..1]
    PE -->|Score P in 0..1| DC[DifficultyController<br/>EMA alpha=0.45 + Hysteresis + Death Decay]
    DC -->|InterpolatedProfile D in 0..1| GM
```

---

## 6. Tabel Parameter Konfigurasi & Kontrol Pemain

### 6.1 Parameter Player (`DeadDepthsPlayerController.cs`)
| Parameter | Nilai Default | Keterangan |
| :--- | :--- | :--- |
| `WalkSpeed` / `RunSpeed` / `CrouchSpeed` | `4.5` / `7.5` / `2.5 m/s` | Kecepatan gerak dasar (dikalikan `0.70` di `MuddyPatch`) |
| `GodModeWalkSpeed` / `GodModeRunSpeed` | `22.0` / `32.0 m/s` | Kecepatan *noclip* saat `[G]` God Mode aktif |
| `MaxHealth` / `MaxStamina` | `100` / `100` | HP dan Stamina maksimal pemain |
| `StaminaDrainRate` / `StaminaRegenRate` | `22/s` / `18/s` | Laju pengurangan saat sprint & regenerasi |
| `MacheteDamage` / `Range` / `Arc` / `MaxHit` | `35` / `2.45m` / `135°` / `2` | Tebasan IK 3-combo (`8` stamina, fatigued fallback `0.65x`) |
| `PistolDamage` / `Range` / `Mag` / `Noise` | `42` / `22m` / `15+15` / `22m` | Aim cone `6.0°->0.6°`, reload `1.35s`, bangunkan zombie `Search` |
| `InteractionScanRadius` | `2.4m` | Radius deteksi `SuppliesCrate` (`OpenDuration = 2.0s`, +`Pistol Ammo`) |

### 6.2 Parameter Zombie AI (`ZombieController.cs` & `SpitterProjectile.cs`)
| Archetype | Max HP | Base Speed | Scale | Attack Range | Parameter Khusus Serangan |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Walker** | `80` | `3.5 m/s` | `1.0x` | `2.0m` | `MeleeDamage = 18`, `MeleeCooldown = 1.4s`, `MeleeHitDelay = 0.35s` |
| **Spitter** | `60` | `6.2 m/s` | `0.95x` | `10.0m` | `Prep = 1.0s`, `Recovery = 3.0s`, Projectile `Speed = 18 m/s`, `Damage = 15` |
| **Charger** | `160` | `2.4 m/s` | `1.30x` | `9.0m` | `Telegraph = 3.0s`, `StepBack = 0.5s`, `ChargeSpeed = 15 m/s`, `ImpactDmg = 35`, `Stun = 5.0s` |
| **Umum (Semua)** | — | Patrol $\le 1.25$ | — | — | `VisionRange = 16m`, `VisionAngle = 110°`, `PatrolRadius = 8m`, `Search Speed = 0.8x` |

### 6.3 Parameter PCG, DDA & Scoring
| Sistem | Parameter | Nilai |
| :--- | :--- | :--- |
| **PCG Grid** | `GridWidth × GridHeight`, `CellSize` | `64 × 64` sel, `2.0m` (`128 × 128m`) |
| **PCG Clusters** | `MinClusters..MaxClusters`, `Radius` | `4..6` cluster, radius `6..9` sel, `CorridorHalfWidth = 1` |
| **Environment** | `AbandonedStructureCount`, `MudPatchCount` | `4` kabin (`5–7 × 5–7`), `3..8` lumpur (`0.70x` speed, interpolasi kontinu $D$) |
| **DDA Weights** | Health / Kills / Time / Damage / Resources | `0.30` / `0.20` / `0.15` / `0.20` / `0.15` (Unassisted HP + Encounter-only) |
| **DDA Continuous** | `InitialD`, `EMA Alpha`, `StepClamp`, `Decay` | `0.20` (`9 Z`, `0 C`), $\alpha = 0.45$, $\pm 0.25$/sektor, Death Decay `-0.15` |
| **DDA Tiers (Hysteresis)** | `Struggling` / `Balanced` / `PerformingWell` | `< 0.34..0.40` / `0.34..0.68` / `>= 0.62..0.68` (Band `0.06`) |
| **DDA Scaling Range** | `TotalZombies`, `ObjectiveGuardRatio`, `Mud` | `5..26` ekor (`Charger` buka di `D >= 0.30`), Guard `20%..60%`, Mud `3..8` |
| **Spawn Proximity** | `MinStartDist`, `EarlyPathPatrols` | `13m` (`6.5` sel, fallback `10m`), patroli awal `13–28m` dari Start |
| **Scoring** | Walker / Spitter / Charger / Crate / Clear Bonus | `100` / `150` / `250` / `150` / `500 × Level` |

### 6.4 Kontrol Pemain
- **`WASD` / `Arrow Keys`:** Gerak isometrik $45^\circ$ | **`Hold RMB`:** Combat Aim Stance (IK, reticle dinamis, *Aim Outline*, backpedal)
- **`Q`:** Swap Weapon (`Machete` $\leftrightarrow$ `M9 Tactical Pistol`) | **`R`:** Reload Pistol (`1.35s`) / Retry saat mati
- **`Tap Shift` (`< 0.20s`):** Dodge (*i-frames*) | **`Hold Shift` (`>= 0.20s`):** Sprint | **`C`:** Crouch Stealth (`0.65x` zombie vision)
- **`LMB` / `Space` / `F`:** Attack (`Machete` Slash Arc / `Pistol` Shot `22m`) | **`T` / `L`:** Tactical Flashlight | **`1` / `2` / `3`:** Quick-Belt (Bandage/Medkit/Adrenaline)
- **`Hold E`:** Buka `SuppliesCrate` (`+1` Supply Intel, `Pistol Ammo`, & item medis, syarat `3/3` Intel + `4.0s` tahan di Helipad)
- **`M`:** Corner Minimap | **`ESC`:** Pause Menu | **`F1`:** Debug Mode | **`G`:** God Mode

---

## 7. Pengujian Formal & Hasil Verifikasi *(Slide 56, 70, & 83)*

### 7.1 Hasil *Automated Tests* (`DeadDepthsAutomatedTests.RunVerification`)
Eksekusi langsung melalui Unity `6000.6.0f1` CLI batchmode pada `Assets/Scenes/DeadDepths.unity` dan `Assets/Scenes/MLAgents_MoveToTarget.unity`:
- **Hasil Verifikasi:** **`TEST SUMMARY: PASSED=289, FAILED=0`** (`EXIT_CODE=0`, `0` compile errors).
- **Cakupan Terverifikasi Otomatis (289 asersi — 269 asersi lama + 20 asersi Test #31):**
  - Seluruh sistem inti (PCG, Prim's MST, BFS Validator, NavMesh, 3 Archetype FSM, Dual-Weapon Machete & Pistol, Continuous DDA, URP See-Through, AudioManager, uGUI HUD, & Praktikum 14 `MLAgents_MoveToTarget.unity` Test #30).
  - **Test #31 (Core Gameplay Hybrid ML Tactical Zombie):** Verifikasi keberadaan & parsing `ZombieTacticalBrain.onnx` (`ModelLoader.Load`), konfigurasi `DeadDepths_Zombie.prefab` (`ZombieTactical`, 10 obs, 5 discrete actions, `InferenceOnly`, `MaxStep=0`), validitas 10 observasi & clamping aksi `0..4`, keamanan `ResolveTacticalDestination` pada NavMesh PCG untuk 5 aksi + guard `NaN/Infinity`, aktivasi ML pada Walker (`Chase`) & Spitter (`Chase` + `Recovery` kecepatan `0.75x`), isolasi `Charger` tetap FSM murni, serta rollback instan saat `GlobalMlTacticsEnabled = false`.
  - **Standalone Build & Smoke Test:** `Builds/DeadDepths.exe` berhasil dibuild bersih (`Errors: 0`) dan lulus uji *headless smoke test* (`-batchmode -nographics`, Level 1 tergenerasi dengan `9` zombie & `0` runtime exception).

### 7.2 Hasil 5 Skenario Uji Formal *(Grounded in Code & Verified Status)*

| No | Skenario Uji | Prasyarat & Langkah Uji | Ekspektasi Sistem | Status Verifikasi |
| :--- | :--- | :--- | :--- | :--- |
| **1** | **Walker FSM (`IdlePatrol` $\rightarrow$ `Chase` $\rightarrow$ `Attack` $\rightarrow$ `Search`) & Punch Occlusion** | Dekati *Walker* di sektor terbuka, lalu sembunyi di balik `StructureWall` $> 4\text{s}$; uji pukulan saat ada zombie di balik tembok vs berbaris. | Walker mengejar, menyerang (`18 dmg`), beralih ke `Search` menuju `[SEARCH TARGET]` (LKP) lalu kembali ke `IdlePatrol` (`[PATROL DEST]`); transisi tercatat di *AI State Change Log*; pukulan menembus barisan zombie (*cleave*) namun terblokir tembok. | **Lulus Otomatis** (Spawn/stats, `StateChangeLog`, punch cleave & wall occlusion) + **Verifikasi Logika Play Mode** (FOV/LOS & timer state runtime). |
| **2** | **Spitter Ranged Attack & Breakable Barricade** | Berdiri dalam radius `10m` di depan *Spitter* dengan `Breakable_Barricade` (`M_YFAM_Plywood`) di antara pemain dan Spitter. | Spitter berhenti `1.0s` (*Preparation*), meluncurkan `SpitterProjectile` (`18 m/s`, `15 dmg`), masuk `Recovery (3.0s)`; proyektil merusak/menghancurkan barikade *breakable* (sedangkan `Unbreakable_Pillar` `M_YFAM_GabionWall` tetap utuh). | **Lulus Otomatis** (Stats Spitter & diferensiasi material/komponen `BlockingObject`) + **Verifikasi Logika Play Mode** (lintasan proyektil & fase `Preparation`/`Recovery`). |
| **3** | **Charger Telegraph, Charge Override & Wall Stun** | Masuk radius `9m` di depan *Charger*, hindari garis merah `ChargerTelegraph` saat `3.0s` selesai agar Charger menabrak tembok/pilar. | Charger melacak arah `3.0s`, mundur `0.5s`, melaju `15 m/s` menonaktifkan `NavMeshAgent`, dan saat menabrak tembok/pilar masuk `Stunned (5.0s)` + *camera shake*, lalu kembali ke `Chase`. | **Lulus Otomatis** (Stats Charger `160 HP / 1.3x` & `ChargerTelegraph` component) + **Verifikasi Logika Play Mode** (fase `SphereCastAll` & recovery stun `5.0s`). |
| **4** | **Terrain `MuddyPatch`, `SuppliesCrate` & URP `ObstructionFadeController`** | Berjalan melewati `MuddyPatch`, tahan `[E]` `2.0s` di dekat `SuppliesCrate`, lalu berjalan ke balik tembok/pohon dari sudut kamera isometrik. | Kecepatan melambat `0.70x` di lumpur; progress bar putih terisi dan crate memberi heal + notifikasi + skor `150`; tembok/pohon penghalang berubah transparan (URP `_Surface = 1`) dan pulih ke material asli saat bebas. | **Lulus Otomatis** (`0.70x` multiplier, `SuppliesCrate` heal/distance guard, URP `ObstructionFadeController` swap & restore) + **Play Mode Visual** (kehalusan transisi visual di URP). |
| **5** | **Multi-Cluster PCG+BFS, Evacuation Scoreboard (`Continue Run` vs `Retry`) & Continuous DDA** | Tekan `[F1]` untuk melihat minimap cluster & `D={DifficultyIndex}` (Sektor 1 warm-up `D=0.20`, `9` zombie, `0` Charger); gunakan `[G]` atau jalan ke `ExtractionHelicopter` (`MainRotor` berputar + asap hijau), pilih `Continue Run`, lalu uji performa tinggi vs death decay (`-0.15`). | BFS valid; masuk kabin memicu `EVACUATION SCOREBOARD` (+`500 × Level`), `Continue Run` menaikkan sektor sambil menyimpan `TotalScore` dan menginterpolasi profil DDA kontinu (`5..26` zombie via EMA $\alpha = 0.45$, hysteresis); `RetryRun` pasca-mati menurunkan `D` (`0.20 -> 0.05`). | **Lulus Otomatis** (15-seed PCG+NavMesh/proximity, `CompleteLevel` $\rightarrow$ `CompletionScreenUI` $\rightarrow$ `ProceedToNextLevel`, EMA + hysteresis + death decay `PistolReserveAmmo`) + **Verifikasi Logika Play Mode** (navigasi manusia di viewport). |

---

## 8. Evaluasi, *Parameter Tuning*, & Keterbatasan Jujur *(Slide 83)*

### 8.1 Evaluasi & *Parameter Tuning* yang Dilakukan
1. **Navigasi & Sinkronisasi Visual (`applyRootMotion = false`):** Selama pengembangan awal, animasi FBX berpotensi menggeser model visual menjauh dari kapsul `CharacterController` / `NavMeshAgent`. Penegakan `applyRootMotion = false` pada `Awake()` dan `LateUpdate()` memastikan *drift* model bernilai `0.00000m`.
2. **Transparansi URP (`ObstructionFadeController`):** Material *Yughues* bertipe URP Lit *Opaque*, sehingga modifikasi alpha lewat `MaterialPropertyBlock` saja tidak membuat tembok/pohon transparan. Solusi kloning material sementara ke mode URP *Transparent* (`_Surface = 1`, `renderQueue = 3000`) dan pemulihan `OriginalSharedMaterials` di alpha `1.0` memastikan karakter tetap terlihat di balik penghalang tanpa merusak batching atau material aset asli.
3. **Submesh Pohon & Rotor Helikopter:** Pemecahan `CreateTreeMesh()` menjadi 2 submesh (batang vs daun) dan pemisahan `CreateHelicopterRotorMesh()` ke child `MainRotor` memungkinkan diferensiasi material kayu/moss serta rotasi baling-baling `720°/s`.
4. **God Mode Exit Safety:** Penambahan `ResolveUnobstructedExitPosition` mencegah pemain terjebak di dalam collider tembok ketika menonaktifkan `[G]` God Mode (*noclip*).
5. **Kecepatan Patroli Spitter:** Patrol speed dibatasi `min(BaseMoveSpeed * 0.45, 1.25 m/s)` agar *Spitter* (`BaseMoveSpeed = 6.2 m/s`) berjalan santai saat berpatroli dan baru berlari cepat saat `Chase`.

### 8.2 Keterbatasan Jujur (*Known Limitations*)
1. **`ZombieState.Investigate` sebagai *Reserved / Deferred Enum*:** Enum `ZombieState.Investigate` terdefinisi di `ZombieArchetype.cs`, namun sengaja tidak diimplementasikan karena belum ada sistem propagasi suara (*noise/hearing stimulus*) pada *vertical slice* ini. Zombie bertransisi langsung dari penglihatan (`IdlePatrol -> Chase`) atau kerusakan (`TakeDamage -> Chase`).
2. **Loadout Senjata Terfokus (*Dual-Weapon* + Quick-Belt):** Sistem persenjataan berfokus pada *Machete* 3-hit slash (max 2 target, stamina) dan *M9 Tactical Pistol* (`15+15` awal + `Pistol Ammo` dari crate + noise aggro `22m`), *Project Zomboid Hold RMB Aim Stance*, *Tap-to-Dodge*, dan *Quick-Belt* (`[1][2][3]`), dilengkapi *Live 3D Main Menu Diorama*, *Pause Menu* (`[ESC]`), dan *Settings Modal*.
3. **Pengujian Play Mode Interaktif:** Seluruh 289 asersi `DeadDepthsAutomatedTests.RunVerification` diverifikasi secara nyata di Unity batchmode (Edit Mode API, uGUI `DeadDepthsUIRoot`/`GameplayHUDCanvas` hierarchy, `ModelLoader.Load` ONNX, & simulasi komponen), ditambah benchmark headless 100 episode `ZombieTacticsTrainer.exe` (`--tactics-eval`) dan headless smoke test `DeadDepths.exe`, sedangkan kualitas visual/kontrol interaktif manusia (mouse/keyboard, render URP di viewport, audio speaker) bergantung pada uji Play Mode langsung di Editor atau `Builds/DeadDepths.exe`.
4. **Skala UI Debug `[F1]`:** Antarmuka utama (`MainMenu`, `GameplayHUD`, `PauseMenu`, `Settings`, `CompletionScreen`) menggunakan uGUI responsif `1920×1080` `ScaleWithScreenSize`, sedangkan panel Debug `[F1]` masih menggunakan IMGUI tetap sehingga pada rasio layar sangat sempit teks baris panjang tidak melakukan *auto-scaling* DPI.

---

## 9. Panduan Urutan Demo Live *(Pertemuan 15 — Slide 72–73)*

Durasi ideal demonstrasi: **5–7 menit**:
1. **Pembukaan & Scene Utama (`0:00–1:00`):** Jalankan `Builds/DeadDepths.exe` (atau Play di `Assets/Scenes/DeadDepths.unity`). Tunjukkan kamera isometrik $45^\circ$, pencahayaan URP, pohon 2-material (`M_YFGM_Dry02` + `M_YFGM_SoilMoss`), audio angin ambient (`SfxCue.Wind`) & suara langkah kaki (`SfxCue.FootGrass`).
2. **Inspeksi PCG, DDA & AI Debug Mode `[F1]` (`1:00–2:30`):** Tekan `[F1]` untuk membuka panel debug:
   - Tunjukkan **Minimap Grid PCG** di panel kanan (`Start Cluster`, `Evacuation Cluster`, jalur koridor Prim's MST, `BFS: VALID`, dan rincian **DDA Profile** aktif).
   - Tunjukkan **FOV Vision Cone**, garis **LOS**, **NavMesh Path**, label **`[PATROL DEST]`**, dan target **`Tgt:Patrol`** pada zombie yang sedang berpatroli.
3. **Demonstrasi 3 Archetype AI, Hybrid ML Tactical Brain (`ML AI: ON vs OFF`) & State Change Log (`2:30–4:15`):**
   - Tunjukkan tombol **`ML AI: ON (Hybrid PPO: Walker & Spitter)`** di panel `[F1]`. Bawa **Machete** mendekati **Spitter** agar terlihat label cyan **`[ML: KITE]`** (termasuk saat fase *Recovery*, tidak lagi diam mematung).
   - Swap ke **Pistol (`[Q]`)** dan tahan **`Hold RMB Aim`** ke arah **Walker/Spitter** → tunjukkan label **`[ML: EVADE]`** / **`[ML: FLANK_L/R]`** saat zombie bermanuver menghindari garis bidik & mengepung dari samping.
   - Klik **`ML AI: OFF`** di `[F1]` untuk membandingkan langsung dengan **FSM klasik** (zombie mengejar lurus & Spitter diam saat Recovery), lalu nyalakan kembali **`ML AI: ON`**.
   - Tunjukkan **Charger** tetap memakai FSM telegraph merah `3.0s` lalu menabrak tembok hingga *stunned* `5.0s`, serta sembunyi di balik tembok untuk memicu `[SEARCH TARGET]` (`Tgt:LKP`) di **AI State Change Log**.
4. **Terrain, Crate & URP See-Through (`4:15–5:15`):**
   - Lewati `MuddyPatch` (`0.70x` slow), tahan `[E]` pada `SuppliesCrate` (progress bar + notifikasi item + heal), lalu berjalan ke balik tembok/pohon untuk menunjukkan efek **tembus pandang URP** (`ObstructionFadeController`).
5. **Evakuasi Helikopter, Scoreboard & DDA Continue Run (`5:15–6:30`):**
   - Aktifkan `[G]` God Mode (atau klik tombol `Warp -> Evac` di Debug Mode `[F1]`) untuk meninjau `ExtractionHelicopter` (`MainRotor` berputar + suar asap hijau URP `ParticleSystem`).
   - Masuk ke kabin helikopter untuk memunculkan **`EVACUATION SCOREBOARD`**, tunjukkan skor performa & perubahan **DDA Tier**, lalu klik **`Continue Run`** untuk membuktikan regenerasi peta baru dengan `TotalScore` tetap tersimpan.
