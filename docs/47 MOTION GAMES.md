# 47 — Motion games (Misi Gerak)

Spesifikasi sumber: `docs/motion/` (GDD Star Catch, Follow the Line, Avoid the Rock, Jump and Duck).

## Alur
- Menu utama: ketuk **rumah telur** di latar → panel **Misi Gerak** dengan 4 kartu:
  1. Catch the Star, 2. Follow the Line, 3. Avoid the Rock, 4. Jump & Duck.
- Kartu: gambar dengan sudut membulat, diisi tanpa ditarik (`AspectFill`, dipotong rata di tepi) dan digambar di
  bawah daun/bunga; papan judul berwarna dengan teks putih bergaris. Ornamen sudah dibersihkan dari sisa latar putih (tepi dan kantong di celah daun; tekstur pakai Alpha Is Transparency).
- Selama pengembangan, tombol **Deteksi** dan **Filter** tetap di menu (juga ada di panel Mode Peneliti).
  Tombol tutup harus **ditahan 1 detik** (cincin terisi; ketukan singkat memunculkan "Tahan untuk keluar").
- Tiap game: hitung mundur 3-2-1 → main 60 detik → layar "Hebat!" (jumlah bintang, Main lagi / Misi lain).
  Selama main (bukan saat hitung mundur), latar diberi blur ringan (`bg-*-blur.png`) supaya bintang, batu dan karakter
  lebih menonjol; di layar "Hebat!" latar kembali tajam.
  Tidak ada game over; meleset hanya diberi isyarat ringan ("Coba lagi!", "Awas!").

## Deteksi gerak (`MotionSensor`)
- Unity tidak punya pelacakan pose bawaan; yang tersedia adalah `WebCamTexture`. Kamera depan dibuka
  (izin diminta), tiap frame diperkecil ke grid abu-abu 40x30 dan dibandingkan dengan frame sebelumnya
  (frame differencing). Nilai gerak per sel meluruh ~3.5/detik. Grid dicerminkan seperti cermin.
- `Energy(titik, radius)`: gerak terkuat di sekitar titik. `Centroid()`: pusat gerak (posisi badan).
- Tanpa kamera/izin: gerakan mouse/sentuhan dihitung sebagai gerak, jadi game tetap bisa dimainkan.
- Gambar kamera (dicerminkan) tampil layar penuh semi-transparan (`CameraOpacity` .55) di atas latar, di bawah bintang/batu, sehingga tangan anak tepat di posisi target.
- Batasan: bukan pelacakan tangan/lutut/lompat seperti di GDD; semua gerakan di titik target dihitung.

## Mekanik
- **Catch the Star:** bintang muncul (urutan tengah → kiri/kanan → campur → tinggi), membesar ~1,2 dtk;
  gerak di bintang (energi > .35, radius .07) = tertangkap (+1). Hilang setelah 6 dtk.
- **Follow the Line:** 5 bentuk (lurus, diagonal, zigzag, gelombang, busur) berupa titik; bintang pemandu
  maju saat ada gerak di/tepat di depannya (koridor .08). Garis selesai = +1, bentuk berikutnya.
- **Avoid the Rock:** 3 jalur. Posisi badan = pusat gerak (dihaluskan). Batu menggelinding ke jalur
  (2,6 dtk); gelombang awal 1 batu, lalu 2 batu (selalu ada 1 jalur aman). Jalur berbahaya merah,
  aman hijau. Beda jalur saat batu tiba = +1, sama = "Awas!".

## Aset
- `Tools/Slice-Motion-Games.py`: dari `Art/MotionGamesSource/*-sheet.png` → `Resources/Motion/`
  (bg-star, bg-line, bg-rock, star, rock).

## Lainnya
- Telur 3D di halaman utama disembunyikan (area ketuknya tetap untuk menetas).
- Air terjun latar utama: dipendekkan agar berhenti di buih (tidak mengenai jembatan) dan condong ~10° ke kiri
  mengikuti gambar (`WaterFlow.Fall.slant`).
- Tes: `MotionGamesPlayTests` (ketuk rumah, menu, ketiga game dengan gerak disuntikkan).
- Tampilan pemain setelah mapping: selalu **Karakter 3D** (tombol pilihan di menu disembunyikan dulu; `MotionGame.UseAvatar3D = false` untuk skeleton). Pilihan: Karakter 3D (`PoseAvatar3D`, filter Kalman S² atau One Euro) atau
  **Skeleton** (`PoseSkeleton`): garis dan titik sendi tepat di posisi yang dilaporkan model (One Euro 2D, sendi yang
  melompat terlalu jauh dari induknya ditarik ke panjang tulang wajar). Karakter 2D kartun sudah dihapus.
- **Dua karakter 3D** (tombol **Karakter: Anak / Chibi** di menu dan kiri-bawah saat main; `CharacterSwitcher.cs`,
  tersimpan di PlayerPrefs). *Anak* = karakter lama dari bentuk dasar; *Chibi* = model `CH_ChibiBoy`
  (`Resources/Characters/CH_ChibiBoy/`, 21 tulang humanoid). Keduanya digerakkan dari kerangka bersama yang sama
  (filter, lantai, kunci kaki, batas sendi); hanya satu yang tampil, dan ganti karakter langsung berlaku di tengah game.
  - Chibi (`HumanoidCharacterRig.cs`) diretarget **dengan rotasi saja**: tiap tulang lengan/kaki diputar searah tulang
    kerangka, badan dan kepala mengikuti frame kerangka (dibagi ke Hips/Spine/Chest/Neck), kaki datar di lantai.
    Skala diatur supaya **tinggi** chibi (pergelangan kaki sampai ujung rambut) = tinggi kerangka, jadi kepala besarnya
    tidak keluar dari atas gambar; pinggul chibi diturunkan sesuai kakinya yang lebih pendek supaya kaki tumpu tetap
    di lantai. Titik tumpu dibaurkan menurut tinggi kedua pergelangan (sama tinggi = masing-masing 50%), bukan
    "pergelangan terendah" yang bisa berganti kiri-kanan karena noise dan menggeser pinggul. Proporsi chibi tidak melar. Lengan dijaga tidak terpelintir (sisi depan lengan menghadap depan badan),
    dan tulang bahu ikut terangkat sampai 30° saat lengan naik di atas 60°, karena lengan baju di model ini sebagian
    juga terikat ke dada (bobot tulang bahu hampir 0), jadi lengan baju terlipat kalau hanya lengan atas yang berputar.
    Sisa lipatan kecil di ketiak adalah bobot skinning model: perbaiki di Blender (lengan baju penuh ke UpperArm,
    bahu dibaurkan Shoulder/Chest) untuk hasil terbaik. Tiap frame
    mulai dari rest pose chibi sendiri (disimpan saat dimuat), jadi ganti karakter berkali-kali tidak menumpuk rotasi.
    Karena chibi menghadap kamera, sisi kiri layar menggerakkan tulang *Right* chibi (tampilan cermin, sama seperti
    karakter lama). Sentuhan bintang/batu memakai tangan, kaki, dan kepala chibi sendiri (yang terlihat = yang kena).
  - Import FBX: **Generic**, bukan Humanoid, karena mesh dan tulang sama-sama bernama `Head` (Unity menolak membuat
    avatar: "Ambiguous Transform"). Avatar Humanoid dibangun saat runtime (`AvatarBuilder`) setelah mesh kembar diberi
    nama `Head_Mesh`. Kalau model diekspor ulang dengan nama mesh unik, import boleh diganti ke Humanoid; kodenya
    memakai avatar hasil import bila valid. Material URP Lit dibuat matte (smoothness 0,12, tanpa pantulan); tekstur
    `tex_eye_iris`, `tex_skin_head`, `tex_shoe_upper` dipasang ulang dari folder `textures/` bila tidak ter-embed.
  - **Batas sendi** per karakter (`JointLimitProfile`, aset yang bisa diedit di Inspector:
    `Resources/Characters/JointLimits_Kid.asset` dan `JointLimits_Chibi.asset`). Diterapkan pada kerangka bersama
    sebagai sudut antar tulang terhadap atas/belakang badan, bukan sumbu Euler tulang model, jadi berlaku sama untuk
    kedua karakter, tidak bergantung sumbu ekspor Blender, dan aman untuk kamera cermin. Isi: siku 0–135° (tidak
    menekuk balik), lengan atas maks 140° dari posisi tergantung (tidak menembus kepala), lutut 0–130° (tidak menekuk
    ke depan), paha maks 105°, kepala pitch ±20 / yaw ±40 / roll ±18 terhadap badan, badan condong 25 / putar 25,
    visibility minimum 0,5, smoothing rotasi tulang chibi 18/detik. Profil Anak lebih longgar (nilai lama).
    Referensi asli: `Art/Characters/CH_ChibiBoy/joint_limits.json` dan `BlazePoseChibiController.cs.txt` (disimpan
    sebagai .txt supaya tidak jadi driver kedua; isinya sudah diterapkan di atas).
- Karakter 3D berdiri di **lantai**: tinggi lantai = tinggi telapak kaki terbawah, bergerak pelan (hanya diperbarui
  saat kedua kaki terdeteksi). Seluruh badan digeser sedikit (maks 0,3 panjang badan) supaya telapak terbawah tepat di
  lantai: kaki tumpu tetap menapak saat satu kaki diangkat, dan getaran pinggul tidak membuat badan naik-turun. Lompat
  jelas (kedua kaki terdeteksi, > 0,18 panjang badan di atas lantai) boleh lepas dari lantai. Kaki yang tidak terdeteksi
  berdiri lurus ke bawah (bukan ikut miring badan) dan badan hanya ditarik turun, tidak diangkat (jongkok tetap terlihat).
  Bayangan di bawah karakter dimatikan (posisinya tetap dihitung). Animasi naik-turun saat diam dihapus.
- **Kaki menapak dikunci**: kaki yang diam di lantai dikunci di tempatnya bersama arah ujung kakinya (lutut dihitung
  ulang dengan IK dua tulang). Tiap kaki punya batas ruang dan waktu: pergelangan asli harus keluar > 0,06 panjang
  badan selama ≥ 0,2 detik baru kaki pindah, lalu meluncur halus ke tempat baru (bukan loncat). Kaki terangkat atau
  bergeser jauh (> 0,2) langsung dilepas (dibaurkan ±0,12 detik). Arah ujung kaki (tumit → jari dari world landmark)
  ditahan saat menapak dan dihaluskan saat bergerak.
  Kaki menapak digambar **lurus** selama jarak pinggul–pergelangan ≥ 90% panjang kaki (tulang diskalakan sedikit, maks
  106%); baru menekuk di bawah itu (jongkok sungguhan), mulai dari lurus tanpa loncatan. Tanpa ini IK dua tulang dekat
  posisi lurus sangat sensitif: perubahan jarak kecil = tekukan lutut besar (kaki terlihat lemas). Arah tekuk lutut
  tetap (ke arah kamera, sedikit ke luar) supaya lutut tidak berpindah sisi.
- **Kunci diam (still-lock)** untuk pangkal badan (pinggul) dan siku (relatif ke bahu, panjang lengan atas tetap):
  titik ditahan selama posisi asli masih di dalam batas (pinggul 0,04, siku 0,045 panjang badan); baru bergerak kalau
  keluar batas ≥ 0,15 / 0,1 detik, atau langsung kalau keluar > 3× batas, lalu meluncur halus (0,06 / 0,05 detik).
  Luncuran juga berhenti begitu target sudah tenang (rata-rata pendek 0,08 detik dan panjang 0,4 detik sama-sama dekat,
  < 50% batas); tanpa ini noise bisa membuat luncuran tidak pernah berhenti dan badan pelan-pelan tenggelam.
  Tangan tidak dikunci supaya tetap cepat menangkap. Kunci ini hanya tampilan: arah tulang yang direkam CSV dan dipakai
  eksperimen tidak berubah. Mode **Tanpa filter** mematikan semua kunci ini supaya benar-benar mentah.
- **Anak dekat ke kamera**: pinggul di tepi bawah gambar hanya tebakan model, jadi tidak dipercaya. Badan digantung dari
  bahu (satu panjang badan ke bawah) dan berdiri tegak (tanpa condong/membungkuk dari pinggul), berpindah halus dalam
  ±0,25 detik supaya karakter tidak meloncat.

## Kalibrasi dan tangan/kaki (update)

- Sebelum main (dan setiap Main lagi): panduan badan tampil. Anak harus **terdeteksi masuk** (gerak di area panduan, `PresenceMotion`), lalu **diam 5 detik** (bar hijau). Dengan model pose, "diam" berarti setiap titik badan (hidung, pergelangan tangan, pinggul, mata kaki) tetap dekat dengan posisi rata-ratanya, kurang dari 0,3 panjang badan (`StillReach`). Tanpa model pose, yang dipakai adalah gerak kamera (`StillLimit`). Masalah singkat, misalnya satu sendi tidak terbaca sesaat atau tangan sedikit goyang, hanya menghentikan bar. Bar baru diulang dari awal kalau masalahnya lebih dari 0,6 detik (`CalibrationGrace`). Tanpa keduanya game tidak pernah mulai (layar kosong/diam tidak dihitung).
- Dengan model pose, bar hijau baru terisi kalau anak **berdiri seperti gambar garis** (`MotionGame.InPlace`): kepala dan pinggul di dalam garis, dan kedua tangan terentang ke samping kira-kira setinggi bahu (pergelangan lebih dari 0,8 panjang badan ke samping dari pinggul, tinggi 0,5–1,6 panjang badan). Tangan kiri atau kanan tidak dibedakan. Senam Kreasi juga meminta kedua mata kaki terlihat. Tanpa model pose, posisi badan tidak bisa diketahui, jadi hanya diam yang dicek.
- Game 1 dan 2 hanya menghitung **tangan dan kaki**: gerak di area badan+kepala (`BodyZone`) diabaikan (`MotionSensor.Ignore`). Bintang hanya muncul di samping/atas (tangan) dan bawah (kaki); garis berada di sisi kiri/kanan, lantai (kaki) dan melengkung di atas kepala.
- Batasan: ini perkiraan berdasarkan posisi berdiri, bukan pelacakan sendi. Untuk pelacakan tangan/kaki sungguhan perlu Unity Sentis + model pose (belum dipasang).
- Game 3 tetap memakai gerak seluruh badan.

## Pelacakan pose (Unity Inference Engine)

- Package `com.unity.ai.inference` 2.6.1 (nama baru Unity Sentis). Model di `Resources/Motion/Pose/`:
  - BlazePose (Google MediaPipe, dari `unity/inference-engine-blaze-pose`, Apache-2.0): `pose_detection.onnx`
    (15,1 MB) + `pose_landmarks_lite.onnx` (5,5 MB) + `anchors.csv`. 33 titik; dipakai ujung jari telunjuk dan
    ujung kaki. Opsi **BlazePose Full**: `pose_landmarks_full.onnx` (12,8 MB, `pose_landmarks_detector_full.onnx`
    dari repo yang sama), lebih akurat tapi lebih lambat. Opsi **BlazePose Heavy**: `pose_landmarks_heavy.onnx`
    (55,2 MB, `pose_landmarks_detector_heavy.onnx`), paling akurat dan paling lambat (untuk perbandingan/E1, kurang
    cocok untuk dimainkan di HP). Dipilih di menu: Lite → Full → Heavy → MoveNet. Gerak kamera bukan pilihan lagi:
    hanya cadangan otomatis saat model gagal dimuat atau error.
  - World landmarks BlazePose (output `Identity_4`, 39×3, meter, berpusat di pinggul) dipakai karakter 3D untuk
    putaran badan/kepala, arah telapak tangan (pergelangan, telunjuk, kelingking) dan arah sepatu (tumit, ujung
    kaki). Badan dan kepala tetap diletakkan dari titik layar 2D.
  - **Filter tulang Kalman S²** (`BoneDirectionFilter.cs`, bawaan karakter 3D, tombol **Filter** di menu untuk
    kembali ke One Euro). Arah 12 tulang diambil dari world landmarks, lalu difilter per tulang: 8 tulang lengan/kaki
    dan 4 tulang "virtual" untuk orientasi badan (pinggul→bahu, bahu kiri→kanan) dan kepala (bahu→telinga,
    telinga kiri→kanan). Dua arah per segmen dijadikan orientasi penuh dengan Gram-Schmidt; sisa kemiringan saat
    kalibrasi diam (maks. 20°) dianggap pose istirahat dan dikoreksi. Batas kartun: condong 35°, putar badan 70°,
    kepala 40° dari badan. Posisi akar (pinggul di layar) tetap dari titik 2D + One Euro karena itu translasi.
  - **Semua mode filter memakai arah tulang 3D yang sama** (world landmarks); bedanya hanya filternya: Kalman S²,
    One Euro pada arah 3D (per komponen lalu dinormalkan, min cutoff 1,2, beta 0,5), gabungan keduanya, Avg + Batas,
    atau Tanpa filter (mentah). Pengecualian: One Euro 2D (jalur layar lama, untuk pembanding).
    Jadi perbandingan E3 adil: data sama, filter beda. CSV merekam keluaran filter mode aktif (`dx,dy,dz`); kolom
    `nis` hanya terisi di mode Kalman. MoveNet (tanpa world landmarks) tetap memakai jalur 2D.
  - **Jarak / ukuran badan 3D-aware**: ukuran badan di layar (= jarak ke kamera) dibagi bagian tulang yang sejajar
    bidang gambar (dari arah 3D badan, min 0,7; garis bahu min 0,5), jadi karakter tidak mengecil saat anak
    membungkuk atau berputar. Ukuran juga memakai kunci diam (batas 4%, 0,3 detik, meluncur 0,15 detik).
    `RelativeDistance` = jarak relatif terhadap frame pertama (perkiraan monokular, bukan meter). Posisi maju-mundur
    tidak digambar terpisah: dari kamera depan, karakter di kedalaman z dengan ukuran tetap terlihat persis sama
    dengan karakter di z = 0 yang diskalakan.
    Komponen:
    K1 `StillCalibrator` mengukur kovarians 3×3 vektor tulang selama 5 detik diam saat mapping (dari selisih
    antar-frame, supaya goyangan badan tidak terhitung), K2 `BoneNoise.Tangent` meneruskannya ke kovarians 2×2
    arah tulang (Eᵀ Σ E / L²), K3 `SphereKalman` = Kalman error-state 4D (sudut + kecepatan sudut) di bola
    dengan gating lunak χ² 9,21 (R diperbesar NIS/9,21, bukan dibuang), Q adaptif dari NIS rata-rata
    (0,3 saat diam sampai 200× saat bergerak) dan bentuk Joseph. Sebelum kalibrasi dipakai prior σxy 8 mm, σz 20 mm. Hasil kalibrasi
    dicetak ke Console (`[BoneFilter] ...`, σ per sumbu dan rasio eigen). Tanpa world landmarks (MoveNet) atau
    di mode One Euro 2D, rig kembali ke jalur layar 2D. Nilai Q dan gate disetel lewat simulasi sintetis, belum
    dengan rekaman nyata.
    Filter bawaan (metode TA): **One Euro ambang lunak** (fmin 0,4, beta 8, k 1, λ 0,75), yang pada studi kelayakan sintetis paling halus pada tambahan lag 100–125 ms (`SoftThreshold_FeasibilityTable`).
    Tombol Filter (urutan): **Kalman S²** → **Kalman S² adaptif** → **Kalman S² + Euro** → **One Euro asli** →
    **One Euro singgung** → **One Euro seragam** → **One Euro berarah** → **One Euro berarah lunak** → **One Euro ambang lunak** → **One Euro 2D** → **Avg + Batas** → **Tanpa filter**.
    - *One Euro asli* (`OneEuro`): One Euro per komponen x/y/z arah tulang, lalu dinormalisasi (min cutoff 1,2, beta 0,5).
    - *One Euro singgung / seragam / berarah* (`OneEuroTangent`, `OneEuroUniform`, `OneEuroDirectional`,
      kelas `DirectionalOneEuro`): tiga tingkat metode TA (proposal Lampiran 2). Semuanya menyaring perubahan arah di
      bidang singgung bola (Log/Exp, basis ikut diputar). *Singgung*: f = fmin + β|ω_i|. *Seragam*: + ambang noise,
      f = fmin + β·max(0, |ω_i| − kσ_rata/Δt). *Berarah*: σ per sumbu eigen R = BᵀΣB/L², f_i = fmin·σ_rata/σ_i +
      β·max(0, |ω_i| − kσ_i/Δt), σ_rata = √((σ1² + σ2²)/2). Laju ω dihaluskan 1 Hz. Parameter `SphereEuroMinCutoff`,
      `SphereEuroBeta`, `SphereEuroK` (bawaan 0,4 / 8 / 1) ditulis ke CSV (`# filter_params`). Kalau σ1 ≈ σ2, sumbu
      eigen tidak tentu; kode memakai sumbu basis supaya pembulatan tidak memutar sumbu ambang.
    - *One Euro berarah lunak* (`OneEuroSoft`): f_i = fmin·(σ_rata/σ_i)^γ + β·max(0, |ω_i| − kσ_rata/Δt), dengan
      `SphereEuroGamma` (bawaan 0,5). γ = 0 sama persis dengan seragam, dan γ = 1 membagi batas dasar seperti berarah.
      Ambang kecepatan memakai σ_rata, supaya gerakan nyata ke arah kedalaman tidak terlambat diikuti.
    - *One Euro ambang lunak* (`OneEuroSoftThreshold`): batas dasar seperti seragam, ambang kecepatan per sumbu
      σ_rata·(σ_i/σ_rata)^λ dengan `SphereEuroLambda` (bawaan 0,75). λ = 0 memakai σ_rata (seragam), λ = 1 memakai σ_i.
      Studi `SoftDirectional_FeasibilityTable` menunjukkan pembagian batas dasar (γ) tidak membantu; keuntungan dan
      kerugian berarah datang dari ambang kecepatan, yang diatur varian ini (`SoftThreshold_FeasibilityTable`).
    - *Kalman S² adaptif* (`KalmanSpeed`): Q dasar 10× lebih kecil (0,03, lebih halus saat diam), dinaikkan oleh
      yang terbesar dari skala NIS dan 1 + (kecepatan / 0,5 rad/s)², dengan kecepatan = perkiraan kecepatan sudut
      filter sendiri (maks 2000×). NIS hanya melonjak di awal gerakan; kecepatan tetap tinggi selama tulang bergerak.
    - *Kalman S² + Euro* (`KalmanEuro`): keluaran Kalman S² dihaluskan lagi dengan One Euro per komponen
      (min cutoff 0,8, beta 2): lebih halus saat diam, cepat terbuka saat bergerak.
    - *Avg + Batas* (`AvgBoundary`, usulan dosen): rata-rata sampel pose dalam jendela waktu, lalu batas + waktu
      tahan + meluncur. Jendela dihitung dalam **detik sampel pose** (hanya sampel baru yang masuk), jadi sama di HP
      30 atau 120 FPS; dulu 100 frame layar (≈1,7 detik di 60 FPS, lag ±0,85 detik, beda tiap FPS). Bawaan: jendela
      0,25 s, batas 4,5° (badan/kepala ×0,875), tahan 0,15 s, meluncur 0,08 s, zona mati 30% batas, lepas paksa 3×
      batas. Bisa diubah di Mode Peneliti → **Atur Avg + Batas** (tersimpan di HP, `AvgBoundarySettings`); nilainya
      ditulis ke CSV (`# avg_boundary: ...`).
    - *Batas lag* (`PoseAvatar3D.LagCapSeconds`, 0 = mati, untuk pengujian): arah tulang hasil filter tidak boleh
      lebih jauh dari arah mentah terbaru daripada arah mentah L detik sebelumnya, ditambah 1σ noise tulang itu
      (supaya noise saja tidak memicunya). Berlaku ke keluaran dan tampilan; keadaan filter tidak diubah. Lag diukur
      di belakang sampel pose terbaru; jeda sampling 12,5 Hz sendiri (±0,05 s) ada di luar batas ini. Test
      perbandingan mengukur semua mode tanpa batas, dibatasi 125 ms, dan dibatasi 75 ms, plus enam versi kekuatan
      Avg + Batas (termasuk versi lama 100 frame).
    - *One Euro 2D* (`OneEuro2D`): jalur asli sebelum arah tulang 3D. Tungkai digambar dari titik sendi layar yang
      di-One-Euro, ditambah tebakan kedalaman. Tidak ada keluaran arah tulang, jadi kolom tulang di CSV kosong.
    - *Tanpa filter* (`BoneFilterMode.Raw`): arah 12 tulang langsung dari world landmarks tiap sampel, tanpa filter
      dan tanpa penghalusan tampilan; posisi akar tetap One Euro. Untuk demo dan melihat noise dengan mata.
    Kolom `nis` di CSV terisi untuk ketiga mode Kalman.
    Test `BoneFilters_JitterAndLatencyTable` membandingkan semua mode pada input sintetis yang sama (diam dengan
    noise, lompat 20°/70°, putar 90°/detik), di keluaran filter dan di lengan yang tergambar. Angka eksperimen
    sebenarnya tetap lewat replay CSV.
  - MoveNet Lightning (Google, dari `Xenova/movenet-singlepose-lightning`, Apache-2.0): `movenet_lightning.onnx`
    (9,4 MB), input int 192x192. 17 titik; dipakai pergelangan tangan dan mata kaki.
- `PoseTracker`: gambar kamera disiapkan di CPU (affine + bilinear), model dijalankan di backend CPU tiap 0,08 dtk.
- `MotionSensor`: kalau pose ditemukan (≤0,5 dtk lalu), `Energy` = apakah tangan/kaki ada di titik itu
  (jangkauan longgar), `Centroid` = pinggul. Kalau tidak, kembali ke deteksi gerak kamera.
- Menu Misi Gerak punya tombol **Deteksi: BlazePose / MoveNet / Gerak kamera** untuk membandingkan.
  Di dalam game: bintang kuning di tangan, biru di kaki; pojok kanan bawah menampilkan model dan waktu proses.
- Perbandingan otomatis: `PoseModelTests` → `Builds/pose-model-comparison.md` (foto contoh handstand).
  Hasil: BlazePose menemukan tangan (bawah) dan kaki (atas) dengan benar, ~19 ms/frame; MoveNet lebih cepat
  (~8 ms/frame) tetapi pada pose terbalik titik-titiknya bertumpuk dengan skor rendah dan tangan tidak terdeteksi.
  Rekomendasi: **BlazePose** sebagai bawaan; MoveNet untuk perangkat lemah. Perlu diuji dengan anak berdiri di depan
  webcam sungguhan.

## Jump and Duck (game 4)

Spesifikasi: `docs/motion/FamilyAdventure_MotionGame04_JumpAndDuck_GDD_Mechanics_Unity3D.md`. Kode: `JumpDuckGame.cs`
(`JumpDuckBody` = kinematika + state machine, `JumpDuckGame` = rintangan dan skor), `OneEuroFilter.cs`.

- **Landmark:** `PoseResult.legs` kini berisi pinggul, lutut, dan mata kaki kiri/kanan (BlazePose 23-28, MoveNet 11-16).
- **Kalibrasi:** selama 5 detik diam, rata-rata tinggi pinggul (`Y_baseline`) dan mata kaki (`Y_floor`) dicatat lewat
  hook baru `MotionGame.Calibrating()` / `Calibrated()`; `L_ref = Y_baseline - Y_floor`. Mata kaki tidak terlihat:
  dipakai panjang kaki tipikal `.32`. Pose baru muncul saat main: 8 sampel pertama menjadi baseline.
- **Sinyal:** `Rise = (Y_hip - Y_baseline) / L_ref`; sudut lutut dari pinggul-lutut-mata kaki (koordinat dikoreksi
  rasio kamera). One Euro Filter (fc_min 1 Hz, beta .007, d_cutoff 1 Hz) pada pinggul dan mata kaki dalam satuan
  piksel referensi (v x 900) serta sudut lutut dalam derajat, karena beta GDD disetel untuk piksel.
- **State machine:** Standing → Airborne (Rise > .10 dan mata kaki > lantai + .05) → Landing (Rise < .04) → Standing.
  Standing → Ducking (Rise < -.15 dan lutut < 135° ditahan >= .3 dtk; angkatan cepat > 1,5 L/dtk membatalkan, jadi
  ancang-ancang lompat bukan merunduk) → Recovered (Rise > -.08 dan lutut > 155°) → Standing. Lutut/mata kaki yang
  tidak terlihat membuat syaratnya dilewati.
- **Rintangan:** muncul di (.5, .65) ukuran .05, tiba setelah 2,4 dtk dengan ukuran .2: kayu (`log`) ke y .14, batu
  gantung (`rock-high`, bertali) ke y .75. Gelombang 1-3: bawah, atas, bawah; lalu acak, tidak pernah 3 sama berturut.
  Jeda 2,5 → 1,8 dtk sepanjang ronde. Pad lantai berkedip merah / pad atas kuning saat rintangan mendekat;
  cue "Lompat!" / "Merunduk!" di tengah jalan.
- **Penilaian:** dari .35 dtk sebelum sampai .25 dtk sesudah tiba (agar anak yang sedikit cepat/lambat tetap
  berhasil). Bawah: Airborne atau Rise > .10. Atas: Ducking atau Rise < -.12. Berhasil = +1, ledakan bintang,
  "Hebat!"/"Keren!". Meleset = "Lompat lebih tinggi!"/"Awas kepalanya!", tanpa pengurangan skor.
- **Cadangan:** panah atas/spasi = lompat (pinggul naik .4 dtk), panah bawah/Ctrl ditahan = merunduk, klik bagian atas
  layar = merunduk, bagian bawah = lompat. Kamera tanpa pose: gerak di atas kepala = lompat, gerak hanya di area
  kepala selama .15 dtk = merunduk (perkiraan kasar).
- **Aset:** belum ada sheet konsep sendiri; `bg-jump` (jalur malam), `log`, dan `rock-high` dipotong dari sheet
  Avoid the Rock (`Tools/Slice-Motion-Games.py`).
- **Tes:** `JumpDuckBody_RecognisesJumpAndDuck` (jitter, jinjit, ancang-ancang, squat ditahan, membungkuk),
  `OneEuroFilter_SmoothsStillAndFollowsFast`, `JumpDuckGame_RespondsToJumpAndDuck` (diam = meleset, gerak benar =
  berhasil untuk kedua jenis, lompat di bawah batu gantung = meleset).

## Layar mapping (scanning)

- Kamera tampil utuh tanpa transparansi, tanpa ditarik dan **tanpa dipotong** (semua yang dilihat lensa, termasuk
  kepala dan kaki; sisa layar diberi bidang gelap; `MotionGame.CameraArea`, `CameraToScreen`). Dulu gambar dipotong
  agar penuh layar (kamera 4:3 di layar 16:10 kehilangan ±17% tinggi). Siluet selalu dimuatkan di dalam area kamera. Background, karakter, timer, skor dan elemen game baru muncul setelah mapping.
- Siluet digambar dengan rasionya sendiri (proporsi anak: kepala besar, kaki pendek) dan diskalakan agar muat
  di layar mana pun, tingginya 80% layar (9%–89%, di atas bar progres); teks petunjuk pindah ke paling atas selama mapping (bar waktu belum tampil) dan kembali ke bawah bar waktu saat main. Bar progres bawah
  baru muncul saat hitungan diam berjalan.
- Panduan = siluet anak pose T (`CalibrationGuide.cs`): garis tepi putih dengan bayangan gelap plus isi
  transparan tipis (putih 18%, tubuh anak tetap terlihat), area di luar siluet digelapkan. Kepala, badan, kedua
  tangan dan kedua kaki (garis dan isinya) berubah hijau (isi 30%) saat sendi pose yang cocok ada di dalamnya;
  selama hitungan diam isi hijau berdenyut pelan. Petunjuk satu per satu: berdiri di tengah → maju/mundur (panjang badan dibanding
  template) → kaki belum kelihatan → geser ke dalam garis → "Rentangkan tangan seperti pesawat!".
- Dengan pose aktif, hitungan diam 5 detik hanya berjalan saat semua bagian cocok. Tanpa model pose (gerak
  kamera) aturan lama tetap berlaku.

## Mode Peneliti dan rekaman data (eksperimen TA)

Untuk data E1–E3. Anak tidak melihatnya: ketuk judul **Misi Gerak** 5 kali dalam 3 detik untuk membuka panel.

- **Peserta P01–P99**: tombol − / +, tersimpan di perangkat.
- **Rekam saat main game**: tiap ronde game biasa juga direkam. Selalu mati lagi setiap aplikasi dibuka.
- **Jarak & cahaya**: jarak kamera ke tumit (m, langkah 0,1) dan cahaya di dada peserta (lux, langkah 10; 0 = belum diukur). Tersimpan di perangkat dan ditulis ke header setiap CSV. Panel ini juga menampilkan urutan orientasi peserta yang dipilih.
- **Mulai sesi rekaman** (`RecordingSession`, ± 6 menit, protokol eksperimen One Euro): mapping pose T 5 detik yang sama dengan game (bagian diamnya = kalibrasi noise), lalu untuk setiap orientasi lengan 0°, 45°, 80° satu langkah posisi dan lima segmen. Urutan orientasi berganti menurut nomor peserta (enam urutan, peserta n memakai urutan ke-(n−1) mod 6). Setiap langkah diawali segmen `transisi` 3 detik. Karakter disembunyikan selama sesi (tetap melacak dan memfilter, jadi kolom `b_*` tetap terisi) dan musik dimatikan.

| Segmen | Detik | Gerakan |
|---|---|---|
| `o<deg>_posisi` | 10 | Berdiri di tanda, atur lengan ke orientasi |
| `o<deg>_diam1` | 10 | Lengan ditahan (jitter) |
| `o<deg>_ayunA_tegak` | 10 | Naik-turun ±40°, 0,5 Hz (lag) |
| `o<deg>_ayunA_datar` | 10 | Kiri-kanan ±40°, 0,5 Hz; pada 0° ke depan 0–80° (lag) |
| `o<deg>_ayunB_datar` | 20 | Kiri-kanan ±20°, 0,1 Hz; pada 0° ke depan 0–40° (lag, gerak lambat) |
| `o<deg>_diam2` | 10 | Lengan ditahan lagi (jitter) |
| `istirahat` | 30 | Di antara orientasi, lengan turun |

Ayunan dipandu bintang yang bergerak di lintasan (tegak untuk ayunan tegak, mendatar untuk ayunan datar) dan bunyi ketukan 60 per menit. Event `step_start` ayunan mencatat `amp_deg`, `freq_hz`, `plane`, dan fase panduan (`guide=sin` mulai dari tengah, `guide=-cos` mulai dari satu ujung, dipakai pada ayunan datar 0°).

Segmen lain di file: `mapping`, `mapping_diam`, `hitung_mundur`, `main` (game biasa), `selesai`.

**File**: `Application.persistentDataPath/Research/<peserta>_<sesi>_<tanggal-jam>.csv`. Di Android: `Android/data/<package>/files/Research` (salin lewat USB atau `adb pull`). Hanya angka, tanpa gambar kamera.

**Isi**: satu baris per inferensi model (ditemukan atau tidak), ditulis setelah pose dipakai karakter, jadi kolom filter live milik sampel yang sama.
- `frame, t, segment, found, has_world, infer_ms, filter_ms` (`t` detik sejak mulai; `filter_ms` = waktu K2+K3 untuk 12 tulang di perangkat).
- 15 sendi × `_u,_v,_z,_wx,_wy,_wz,_vis,_pres,_seen` (world landmarks dalam meter, berpusat di pinggul, dicerminkan; `vis/pres` skor mentah model).
- 8 titik tambahan BlazePose (jari, tumit, ujung kaki) × `_u,_v,_wx,_wy,_wz,_vis,_pres,_seen`.
- 12 tulang × `b_<tulang>_dx,_dy,_dz,_nis,_live`: arah hasil filter live dan NIS (catatan: in-game memakai Q adaptif, jadi E2 dihitung ulang lewat replay dengan Q tetap).
- Baris `#` berisi metadata (perangkat, model, filter, `filter_params` = parameter filter aktif, `conditions` = jarak dan lux) dan event (`orientation_order`, `still_calibration_done` dengan σ per tulang, `calibration_sigma` = kovarians lengkap per tulang dalam m² (xx xy xz yy yz zz) beserta panjang L dan jumlah sampel, `step_start/step_end`, `rates` = laju frame kamera dan render tiap 5 detik, `skipped_runs`, `end`).
- Kamera diperiksa sekali per frame render, jadi `t` terkuantisasi ke waktu frame (± 16 ms pada 60 FPS). Lebih presisi dari itu perlu plugin kamera native.

```python
import pandas as pd
df = pd.read_csv("P01_rekaman-berskrip_20261221-100000.csv", comment="#")
diam = df[df.segment.str.contains("_diam") & (df.found == 1)]
ayun = df[df.segment.str.contains("_ayun") & (df.found == 1)]
```
