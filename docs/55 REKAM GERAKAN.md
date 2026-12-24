# Rekam Gerakan (blok dari rekaman kamera)

Rekam Gerakan adalah bagian dari Petualangan Gerak ([docs/54](54%20PETUALANGAN%20GERAK.md)). Guru merekam gerakannya sendiri di depan kamera dengan memakai **sarung tangan dan kaus kaki berwarna**. Rekaman itu menjadi blok **Gerakan Rekaman** yang bisa dimasukkan ke level mana pun. Saat dimainkan, setiap gerakan guru berubah menjadi bagian dari permainan yang sudah ada:

| Gerakan guru saat merekam | Yang datang ke anak saat bermain |
|---|---|
| Geser ke jalur kiri, tengah, atau kanan | Gelombang batu di dua jalur lain (Avoid the Rock), jadi anak harus pindah ke jalur yang sama dengan guru |
| Lompat dengan dua kaki | Kayu yang harus dilompati (Jump & Duck) |
| Merunduk atau jongkok | Batu gantung yang harus dihindari dengan merunduk (Jump & Duck) |
| Menahan tangan di atas kepala atau ke samping | Bintang tangan di tempat yang sama (Catch the Star) |
| Melangkahkan satu kaki ke samping | Bintang kaki di tempat yang sama |
| Tepuk tangan (kedua tangan bertemu di depan badan) | Bintang pink yang harus ditepuk dengan kedua tangan |
| Jalan di tempat (angkat kaki bergantian) | Bintang kaki rendah di samping badan, setinggi lutut, yang harus diraih dengan mengangkat kaki |

Setiap batu, kayu, atau bintang **sampai ke anak pada saat yang sama** dengan saat guru membuat gerakannya di rekaman, ditambah 3,5 detik di awal supaya benda pertama sempat datang.

Warna hanya membantu membaca gerakan guru. Anak **tidak perlu** memakai sarung tangan atau kaus kaki. Anak dideteksi oleh model pose seperti di permainan lain.

Kode:
- `MotionRecording.cs`: data rekaman dan penyimpanannya (`MotionRecording`, `RecordingLibrary`), pelacak warna (`ColorTracker`), pembelajar warna (`HueLearner`), dan penganalisis gerakan (`RecordingAnalyzer`).
- `MotionRecorder.cs`: layar rekam (`RecorderGame`) dan blok rekaman saat dimainkan (`RecordedMechanic`).
- `LevelStudio.cs`: layar daftar rekaman, persiapan rekam, dan pilihan rekaman di editor.
- Tes: `Tests/PlayMode/RecordingPlayTests.cs`.

## Cara memakai (guru / orang tua)

1. Di peta level ketuk **Rekam gerakan**. Muncul daftar rekaman dengan tombol **Coba** dan **Hapus** di setiap rekaman.
2. Ketuk **Rekam baru**. Isi **nama**, atur **lama rekam** dengan tombol − dan + (5 sampai 300 detik, naik turun 5 detik), lalu pilih **warna sarung tangan** dan **warna kaus kaki** (Merah, Oranye, Kuning, Hijau, Biru, Ungu, atau Merah muda; keduanya tidak boleh sama). Bawaannya sarung tangan Kuning dan kaus kaki Biru, dan pilihan ini diingat untuk rekaman berikutnya.
3. Ketuk **Mulai rekam**:
   - Pakai sarung tangan dan kaus kaki sesuai warna pilihan tadi. Warna kiri dan kanan sama.
   - Berdiri di dalam garis dengan tangan terentang dan diam 5 detik. Di sini warna sarung tangan dan kaus kaki dikenali dari posisi tangan dan kaki, dan ukuran badan guru diukur. Titik berwarna sudah tampil sejak kalibrasi, jadi guru langsung tahu apakah sarung tangan dan kaus kaki terbaca.
   - Setelah hitungan mundur, bergerak bebas sampai waktu habis. Titik berwarna di layar (warna sarung tangan dan warna kaus kaki) menunjukkan yang terbaca.
4. Di akhir muncul ringkasan, misalnya "Menjadi: 3 bintang tangan, 2 geser, 1 lompat." Pilihannya **Simpan**, **Rekam ulang**, atau **Batal**.
5. Di editor level ketuk blok **Gerakan Rekaman**:
   - Blok otomatis memakai rekaman terbaru. Kalau belum ada rekaman sama sekali, daftar rekaman langsung terbuka untuk merekam.
   - Tombol **Pilih rekaman** di panel kanan membuka daftar rekaman dengan tombol **Pakai**.
   - **Tingkat** mengatur kecepatan putar rekaman: Mudah 70%, Sedang 85%, Sulit 100% (secepat rekaman aslinya). Batu dan kayu juga datang sedikit lebih pelan di tingkat Mudah, dan bintang menunggu lebih lama.
   - Blok rekaman tidak punya jumlah. Lamanya mengikuti rekaman.

Level yang memakai blok rekaman tidak bisa disimpan kalau rekamannya sudah dihapus. Guru harus memilih rekaman lain dulu. Saat dimainkan, blok yang rekamannya hilang atau kosong dilewati.

## Cara gerakan dibaca

Setiap frame kamera diperkecil menjadi 80 × 60 titik. Titik yang warnanya dekat dengan warna sarung tangan atau kaus kaki ditandai, lalu titik-titik yang bersentuhan menjadi satu gumpalan. Dua gumpalan terbesar dari setiap warna dianggap dua tangan dan dua kaki.

Titik dihitung hanya kalau warnanya cukup terang (kecerahan ≥ 0,25) dan cukup pekat. Batas kepekatannya dipelajari saat kalibrasi untuk setiap warna (lihat **Belajar warna**); kalau gagal dipelajari, batasnya 0,25. Selisih warna yang masih diterima adalah 22° di lingkaran warna. Warna kulit, abu-abu, dan biru tua yang gelap tidak ikut terbaca.

**Memilih gumpalan yang benar.** Di ruangan sering ada benda berwarna mirip, misalnya kursi kuning, celana biru, atau dinding. Karena itu gumpalan disaring dulu:
- Ukurannya minimal seperempat dari ukuran sarung tangan atau kaus kaki saat kalibrasi.
- **Cadangan dari model pose.** Kalau sarung tangan atau kaus kaki tidak terbaca dua-duanya (misalnya lantai atau pintu berwarna mirip, atau kedua kaki rapat jadi satu gumpalan), posisi tangan atau kaki diambil dari model pose. Gumpalan yang lebih dari 4 kali ukuran sarung tangan atau kaus kaki saat kalibrasi (lantai, pintu, dinding) ditolak.
- Kalau model pose aktif, untuk setiap tangan atau kaki menurut model pose diambil gumpalan yang paling dekat, asalkan jaraknya masih dekat (sekitar 0,35 tinggi tangan terentang). Gumpalan yang jauh dari badan diabaikan. Kalau model tidak membaca tangan atau kaki, yang dipakai adalah pergelangan tangan atau mata kaki. Kalau model kehilangan badan sama sekali, gumpalan dicari di dekat posisi sarung tangan atau kaus kaki terakhir (paling lama 0,5 detik). Baru setelah itu dipakai dua gumpalan terbesar.
- **Kaus kaki selalu di bawah pinggul.** Gumpalan warna kaus kaki di atas pinggul (misalnya baju yang warnanya mirip) tidak pernah dianggap kaki.
- Saat kalibrasi, sarung tangan dan kaus kaki baru dipakai untuk mengukur badan kalau letaknya masuk akal: kedua tangan berjauhan di kiri dan kanan kaki, dan jelas di atas kaki. Kalau tidak masuk akal, ukuran badan diambil dari model pose.
- Di layar rekam, yang ditampilkan hanya penanda dari warna (titik berwarna sarung tangan di tangan, titik berwarna kaus kaki di kaki), bukan bintang dari model pose. Jadi yang terlihat adalah yang benar-benar dipakai. Titiknya bergerak halus. Kalau kedua kaki rapat dan terbaca sebagai satu gumpalan, kedua titik kaki ikut bergeser bersama gumpalan itu, tidak meloncat ke satu titik.
- Selama merekam, gerakan yang terbaca langsung muncul di layar, misalnya "Terbaca: lompat", beserta ringkasan "Sejauh ini: …".

**Belajar warna.** Selama 5 detik kalibrasi, warna dipelajari dari piksel di sekitar tangan dan kaki:
- Kalau model pose aktif, posisi tangan dan kaki diambil dari model pose. Kalau tidak, dari ujung lengan dan kaki gambar garis.
- Hanya piksel yang selisihnya paling banyak 25° dari warna pilihan guru yang dipelajari, jadi kulit atau dinding tidak pernah ikut terpelajari. Kalibrasi hanya menyesuaikan warna dengan cahaya ruangan.
- Dari piksel itu dipelajari dua hal: warna rata-ratanya dan **seberapa pucat** warnanya di kamera. Batas kepekatan diatur 0,6 × kepekatan yang paling umum (antara 0,15 dan 0,45). Sarung tangan kuning yang tampak pucat di ruangan redup jadi tetap terbaca.
- Kalau kurang dari 12 piksel yang cocok, warna pilihan dengan batas 0,25 yang dipakai.

**Ukuran badan.** Saat kalibrasi diukur tiga hal: titik tengah (di antara kedua kaus kaki), lantai (tinggi kaus kaki), dan tinggi tangan terentang di atas lantai. Posisi bintang disimpan dalam **satuan badan**: lantai di 0 dan tangan terentang di 1. Saat dimainkan, posisinya dipetakan ke ukuran badan anak dari kalibrasi anak, jadi jangkauan guru yang tinggi tetap pas untuk anak kecil.

**Aturan setiap gerakan** (`RecordingAnalyzer`):

| Gerakan | Aturan |
|---|---|
| Geser | Titik tengah badan (pinggul dari model pose; kalau tidak ada, di antara kedua kaus kaki selama jaraknya masuk akal, kurang dari 1,2 satuan badan; kalau tidak ada juga, di antara sarung tangan) bergeser lebih dari 0,3 satuan badan dari posisi guru saat kalibrasi (kira-kira satu langkah, jadi tetap terbaca di ruangan sempit), dan bertahan minimal 0,35 detik. Kembali ke tengah kalau jaraknya kurang dari 0,18. Saat posisi badan tidak diketahui, waktu bertahan tidak dihitung. Waktunya diambil dari saat guru tiba di jalur itu. |
| Lompat | Dengan model pose: pinggul naik lebih dari 0,15 satuan badan **dan** kepala juga terbaca naik (pinggul yang naik tanpa kepala, atau saat kepala tidak terbaca, adalah model yang meleset). Tanpa model pose: kedua kaki naik lebih dari 0,06 di atas lantai. Harus bertahan minimal 0,1 detik. Jeda minimal antar-lompatan 0,5 detik. |
| Merunduk | Hidung (model pose) turun lebih dari 0,2 satuan badan. Tanpa model pose: kedua sarung tangan turun di bawah 0,25 (setinggi lutut). Harus bertahan minimal 0,25 detik. |
| Bintang tangan | Sarung tangan **datang dari tempat lain** (berpindah lebih dari 0,3 satuan badan dalam 1,5 detik terakhir) lalu diam (bergeser kurang dari 0,12 dalam 0,25 detik), di atas kepala, atau terangkat dan menjauh ke samping. Tangan yang tergantung atau di depan dada tidak dihitung. Benda diam di ruangan tidak pernah berpindah, jadi tidak menjadi bintang. |
| Bintang kaki | Jarak kedua kaki melebar lebih dari 0,45 satuan badan dibanding saat berdiri, lalu kaki yang keluar (setelah berpindah, seperti bintang tangan) diam sebentar. Tidak dihitung saat guru sedang pindah jalur. |
| Tepuk tangan | Kedua tangan berjarak kurang dari 0,25 satuan badan di depan badan (setinggi pinggang sampai di atas kepala), padahal dalam 1 detik sebelumnya keduanya berjauhan (lebih dari 0,5). Kalau kedua sarung tangan menyatu jadi satu gumpalan di depan badan, gumpalan itu dianggap kedua tangan. Saat dimainkan, bintangnya hanya terhitung kalau kedua tangan anak sampai ke bintang. |
| Angkat kaki | Satu kaki terangkat lebih dari 0,12 satuan badan di atas kaki yang lain, dan kaki yang lain tetap di bawah. Bintangnya di titik tertinggi angkatan itu. Kalau kaki yang terangkat berganti sisi, terhitung langkah berikutnya. Geser-geser kaki yang kecil tidak dihitung. Saat dimainkan, bintangnya diletakkan di samping badan setinggi lutut dan hanya bisa ditangkap dengan kaki. |

Ada tiga aturan tambahan:
- Bintang tidak dibuat di 0,8 detik pertama (guru baru melepas pose kalibrasi), saat melompat, atau saat merunduk.
- Bintang muncul minimal 0,6 detik dari bintang sebelumnya, dan tidak di tempat yang sama dalam 3 detik.
- Kejadian yang berjarak kurang dari 0,45 detik dirapikan. Batu, lompat, dan merunduk lebih diutamakan daripada bintang.
- Saat kehilangan badan (misalnya tangan di atas kepala), model pose kadang memberi satu atau dua frame pinggul atau kepala yang meloncat jauh. Setiap nilai pinggul dan kepala dibandingkan dengan nilai tengah (median) frame-frame dalam 0,3 detik di sekitarnya. Nilai yang jauh dari median tidak dipakai. Gerakan sungguhan seperti lompat atau langkah berlangsung lebih lama, jadi tetap terbaca.

Diuji dengan data sintetis:
- Berdiri diam dengan getaran kecil tidak menghasilkan apa pun.
- Menggeser-geser kaki sedikit juga tidak menghasilkan apa pun. Jalan di tempat dengan lutut terangkat menghasilkan bintang angkat kaki kiri dan kanan.

## Saat dimainkan (`RecordedMechanic`)

- Batu memakai mekanik Avoid the Rock. Kayu dan batu gantung memakai mekanik Jump & Duck, dan datang ke arah posisi anak saat itu.
- Bintang tangan dipindah ke luar badan kalau jatuh di area badan. Bintang kaki diletakkan minimal 0,17 lebar layar dari tengah badan anak, supaya kaki yang berdiri diam tidak langsung mengenainya.
- Bintang bisa ditangkap setelah 0,6 detik. Bintang menunggu 5, 4, atau 3 detik (Mudah, Sedang, Sulit) sebelum hilang.
- **Selama bintang menunggu ditangkap, rekaman ikut berhenti.** Batu, kayu, atau bintang berikutnya baru datang setelah bintang itu ditangkap atau hilang, jadi gerakan datang satu per satu sesuai urutan guru. Bintang yang direkam bersamaan (kurang dari 1 detik, misalnya kedua tangan) tetap muncul bersama.
- Skor blok adalah jumlah bintang, batu yang dilewati, kayu yang dilompati, dan batu gantung yang dihindari.

## Hal yang perlu diperhatikan saat merekam

- **Jangan pakai baju atau celana yang warnanya sama dengan kaus kaki** (misalnya kaus abu-kebiruan dengan kaus kaki biru).
- **Hindari pakaian atau latar yang warnanya mirip penanda.** Celana jeans biru bisa terbaca sebagai sarung tangan biru. Dinding atau karpet hijau bisa terbaca sebagai kaus kaki. Kalau perlu, pakai sarung tangan dengan warna yang tidak ada di ruangan, misalnya oranye atau merah muda. Warnanya akan dipelajari otomatis saat kalibrasi.
- **Cahaya ruangan harus cukup terang.** Di ruangan yang redup, warna menjadi gelap dan tidak terbaca.
- **Seluruh badan harus terlihat dari kepala sampai kaki**, terutama kaus kakinya.
- **Gerakannya harus jelas.** Tahan tangan sebentar di ujung raihan, lompat dengan dua kaki, dan geser sampai benar-benar di jalur samping.

## Diagnosis (untuk developer)

Di Unity Editor dan development build, setiap rekaman juga menyimpan file diagnosis di `level-gerak/rekaman/diagnosis/<waktu>/` di dalam folder data aplikasi. Di Windows, folder ini ada di `%USERPROFILE%\AppData\LocalLow\FamilyAdventure\Motion Game\`. Isinya:
- `kalibrasi.png` dan satu gambar kamera setiap 1,5 detik (`003.0.png` dan seterusnya). Gambarnya dicerminkan seperti layar, dengan tanda:
  - titik merah muda: piksel berwarna sarung tangan;
  - titik sian: piksel berwarna kaus kaki;
  - kotak merah: sarung tangan yang dipakai;
  - kotak oranye: kaus kaki yang dipakai;
  - kotak putih: tangan dan kaki menurut model pose.
- `rekaman.json`: semua sampel (posisi sarung tangan, kaus kaki, dan model pose per frame), warna yang dipelajari, ukuran badan, dan kejadian yang terbaca.

## Format file

Rekaman disimpan sebagai JSON di `level-gerak/rekaman/<id>.json` di dalam folder data aplikasi:

```json
{
  "id": "20261212-101500-123",
  "name": "Gerakan 1",
  "duration": 20.0,
  "events": [
    { "type": 2, "t": 2.07, "x": 0.0, "y": 0.0, "lane": 0 },
    { "type": 3, "t": 5.0, "x": 0.0, "y": 0.0, "lane": 1 },
    { "type": 0, "t": 6.8, "x": 0.27, "y": 1.3, "lane": 1 }
  ]
}
```

Jenis kejadian (`type`): 0 bintang tangan, 1 bintang kaki, 2 batu (`lane` = jalur yang aman), 3 lompat, 4 merunduk. `t` adalah detik sejak rekaman mulai. Untuk bintang, `x` dan `y` adalah posisinya dalam satuan badan.

Di file level, blok rekaman ditulis `{ "kind": "rekaman", "difficulty": 1, "count": 1, "recording": "<id rekaman>" }`.
