# Motion Game

Versi ringan dari modul **Motion Game** pada game Family Adventure, dipisah untuk penelitian tugas akhir di bidang computer vision. Repository ini hanya berisi enam permainan kamera (termasuk editor senam dan editor level) dan pipeline deteksi geraknya; seluruh fitur lain (onboarding, buku, Companion, Sanctuary, backend, dan sebagainya) tidak disertakan agar project lebih ringan dibuka dan dijalankan.

## Kredit

Motion Game berasal dari game **Family Adventure** karya [AIKABAYAN](https://github.com/AIKABAYAN). Kode awal, aset, dan desain permainan diambil dari repository [AIKABAYAN/FamilyAdventure](https://github.com/AIKABAYAN/FamilyAdventure) pada commit `4323296`. Source lengkap game tersebut tetap berada di repository itu.

## Permainan

| Permainan | Gerakan dasar | Cara kerja |
|---|---|---|
| Catch the Star | Menjangkau (reach) | Bintang muncul di sekitar badan; gerakkan tangan atau kaki ke bintang untuk menangkapnya. |
| Follow the Line | Menelusuri (trace) | Bintang pemandu berjalan di sepanjang garis selama tangan atau kaki bergerak di atasnya. |
| Avoid the Rock | Bergeser (shift) | Batu datang ke satu atau dua dari tiga jalur; geser badan ke jalur yang aman. |
| Jump & Duck | Melompat dan merunduk | Gelondongan kayu datang di bawah (lompat), batu gantung datang setinggi kepala (merunduk). Dinilai dari pinggul, lutut, dan mata kaki hasil pose. |
| Senam Kreasi | Rangkaian gerakan senam | Guru atau orang tua menyusun senam di layar editor dari 15 gerakan jadi (angkat tangan, rentang, pinggang, tepuk, lutut, jalan di tempat, langkah, jongkok, lompat, tengok), mengatur ketukan dan tempo, lalu memainkannya. Kakak senam memperagakan; tiap pose kunci yang tercapai memberi bintang. Lihat [docs/53](docs/53%20SENAM%20KREASI.md). |
| Petualangan Gerak | Gabungan keempat permainan | Peta level dari mudah ke sulit, dan editor level: guru menyusun blok permainan (misalnya Bintang Tangan, Batu Zigzag, Lompat), memilih tingkat Mudah/Sedang/Sulit dan jumlahnya, lalu memainkannya berurutan dalam satu sesi. Guru juga bisa **merekam gerakannya dengan kamera** (memakai sarung tangan dan kaus kaki berwarna): geser, lompat, merunduk, dan raihan berubah menjadi batu, rintangan, dan bintang. Lihat [docs/54](docs/54%20PETUALANGAN%20GERAK.md) dan [docs/55](docs/55%20REKAM%20GERAKAN.md). |

Setiap ronde: kalibrasi (anak berdiri di dalam garis dengan tangan terentang dan diam 5 detik), hitung mundur, main 60 detik (Senam Kreasi dan Petualangan Gerak: sepanjang senam atau levelnya), lalu layar hasil. Tidak ada game over; meleset hanya diberi isyarat ringan.

## Pipeline computer vision

1. **Kamera** – `WebCamTexture` membuka kamera depan pada 320x240, 30 fps (izin diminta melalui `MobilePermissions`).
2. **Frame differencing** (`MotionSensor`) – tiap frame diperkecil menjadi grid abu-abu 40x30, dibandingkan dengan frame sebelumnya, lalu nilai gerak per sel meluruh seiring waktu. Grid dicerminkan seperti cermin.
3. **Estimasi pose** (`PoseTracker`, Unity Inference Engine, backend CPU):
   - **BlazePose** (Google MediaPipe): detektor orang + landmarker 33 titik.
   - **MoveNet Lightning** (Google): satu jaringan 17 titik, lebih cepat.
   Bila pose terdeteksi, tangan, kaki, dan pinggul dipakai langsung; frame differencing menjadi cadangan. Pose mentah dari model tidak dihaluskan di sensor: penghalusan jitter dilakukan di avatar (filter tulang Kalman S², Avg + Batas, One Euro, One Euro berarah, One Euro seragam, atau tanpa filter), dan ResearchRecorder mencatat landmark mentahnya.
4. **Cadangan tanpa kamera** – gerakan mouse atau sentuhan dihitung sebagai gerak, sehingga game tetap bisa dicoba dan diuji.

Tombol **Deteksi** di menu misi berganti antara BlazePose, MoveNet, dan gerak kamera saja, untuk membandingkan ketiganya (Jump & Duck paling baik dengan model pose, karena membutuhkan lutut dan mata kaki). Waktu inferensi per frame tampil di pojok kanan bawah saat bermain.

## Menjalankan

1. Pasang Unity **6000.6.0f1** melalui Unity Hub.
2. Di Unity Hub pilih **Add project from disk**, lalu pilih folder repository ini.
3. Buka scene `Assets/_Project/Scenes/MotionGame.unity` dan tekan **Play**. Menu misi langsung terbuka.

Pembukaan pertama memerlukan koneksi internet untuk mengunduh package Unity.

## Pengujian

```powershell
.\Tools\Test-Project.ps1
```

Script ini menjalankan PlayMode test di Unity batch mode:

- `MotionGameAppTests` – scene `MotionGame` membuka menu misi; kamera belum menyala sebelum misi dipilih.
- `MotionGamesPlayTests` – empat permainan pertama merespons gerak (memakai gerak buatan, tanpa kamera), serta uji kinematika Jump & Duck (`JumpDuckBody`) dan `OneEuroFilter`.
- `KreasiPlayTests` – setiap template gerakan tercapai oleh posenya sendiri dan tidak oleh pose berdiri; timeline mengikuti ketukan dan tempo; senam tersimpan, terbaca, dan terhapus; senam dibuat di layar editor lalu dimainkan (anak tiruan yang meniru kakak senam mendapat bintang, yang diam tidak).
- `SphereOneEuroTests` – One Euro berarah dan seragam dicocokkan dengan vektor uji acuan, ditambah uji sifatnya (tanpa kamera).
- `PoseModelTests` – BlazePose dan MoveNet dijalankan pada foto uji; hasil waktu dan posisi ditulis ke `Builds/pose-model-comparison.md`.

Hasil test ada di `Logs/playmode-results.xml`, screenshot di `Builds/Screenshots/`.

## Struktur

```text
Assets/_Project/
  Scripts/MotionGame/   MotionGames (menu + 3 permainan), JumpDuckGame (permainan 4),
                        SenamKreasi + KreasiGame + KreasiStudio (permainan 5 dan editornya),
                        OneEuroFilter, MotionSensor, PoseTracker,
                        MotionGameApp (titik masuk), UiKit, IntroIcons, MobilePermissions
  Resources/Motion/     Latar, sprite bintang/batu/kayu, model ONNX di Pose/
  Resources/Fonts|Decor Font Sniglet (OFL) dan ornamen UI
  Art/MotionGamesSource Sheet sumber sprite dan foto uji pose
  Scenes/MotionGame.unity
  Settings/             Render pipeline (URP mobile)
  Tests/PlayMode/
docs/
  10 MOTION GAME.md     Aturan produk Motion Game
  47 MOTION GAMES.md    Catatan implementasi
  53 SENAM KREASI.md    Editor senam: template gerakan, aturan, penilaian, format file
  54 PETUALANGAN GERAK.md  Editor level: blok permainan, tingkat, level bawaan, format file
  55 REKAM GERAKAN.md   Blok dari rekaman kamera: penanda warna, aturan gerakan, format file
  motion/               GDD keempat permainan dan sheet konsep aset
Tools/
  Slice-Motion-Games.py Memotong sheet sumber menjadi sprite di Resources/Motion
  Test-Project.ps1
```

## Perbedaan dengan project asli

- Menu misi dibuka langsung oleh `MotionGameApp` saat scene `MotionGame` dimuat, bukan dari rumah telur di menu utama.
- Package yang tidak dipakai Motion Game dihapus (2D animation/tilemap/spriteshape, Timeline, Visual Scripting, tutorial, dan lainnya).
- Namespace tetap `FamilyAdventure.Presentation` dan nama class tidak diubah, sehingga perbaikan di sini bisa disalin kembali ke Family Adventure.
- Identitas aplikasi: nama produk "Motion Game", package id `com.weirdokitten.motiongame`, agar bisa dipasang berdampingan dengan game lengkap.

## Aturan produk

Motion Game dimulai dengan sengaja oleh pengguna, kamera hanya aktif selama bermain, dan anak tidak diberi penilaian performa. Pengukuran akurasi untuk penelitian boleh dilakukan secara internal, tetapi tidak ditampilkan sebagai nilai kepada anak.
