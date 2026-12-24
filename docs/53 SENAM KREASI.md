# Senam Kreasi

Senam Kreasi adalah permainan kelima di menu misi. Guru atau orang tua menyusun senam sendiri dari **balok gerakan yang sudah jadi**: memilih gerakan, mengatur berapa ketukan tiap gerakan, dan mengatur tempo. Tidak ada koordinat yang perlu diisi dan tidak perlu video.

Kode: `Scripts/MotionGame/SenamKreasi.cs` (template gerakan, timeline, penyimpanan, figur), `KreasiGame.cs` (permainan), `KreasiStudio.cs` (layar editor). Tes: `Tests/PlayMode/KreasiPlayTests.cs`.

## Cara memakai (guru / orang tua)

1. Di menu misi pilih kartu **Senam Kreasi**. Muncul daftar senam: dua contoh bawaan (Senam Pagi, Senam Lompat) dan senam yang pernah disimpan.
2. **Buat senam baru**, atau **Ubah** senam yang ada.
3. Di layar editor:
   - ketuk gerakan di kotak *Pilih gerakan*; gerakan masuk ke *Urutan senam* setelah gerakan yang sedang dipilih;
   - ketuk kartu di urutan untuk memilihnya, lalu atur **ketukan** (2–16), **Geser kiri/kanan**, **Salin**, atau **Hapus**;
   - atur **Tempo** (60–130 ketukan per menit; di bawah 80 lambat, sampai 100 sedang, di atas itu cepat);
   - **Lihat gerakan** memutar seluruh senam pada figur kakak senam;
   - **Simpan**, lalu **Mainkan**.
4. Contoh bawaan tidak bisa dihapus. Mengubah lalu menyimpan contoh membuat senam baru, contohnya tetap ada.

Senam tersimpan sebagai file JSON di `Application.persistentDataPath/senam-kreasi/`.

## Saat dimainkan

Kalibrasi sama dengan permainan lain: anak berdiri di dalam garis dan diam 5 detik. Dengan model pose, bar hijau baru terisi kalau kepala dan pinggul anak benar-benar ada di dalam garis dan kedua tangan terentang seperti gambar garis (`MotionGame.InPlace`). Senam Kreasi juga meminta kedua mata kaki terlihat, karena beberapa gerakan dinilai dari kaki. Saat itu ukuran badan anak diukur dari pose (titik tengah pinggul dan panjang badan dari pinggul ke bahu). Sesudah hitung mundur:

- **Kakak senam** (kanan) memperagakan gerakan sesuai tempo. Anggota badan yang dinilai diberi warna kuning.
- **Bayangan** figur yang sama ditempel di badan anak, dan **bintang** menandai tempat tangan, kaki, atau kepala harus sampai.
- Nama gerakan muncul di atas layar, hitungan ketukan di bawah figur, dan gerakan berikutnya ditulis di bawahnya.
- Setiap pose kunci yang tercapai memberi satu bintang. Meleset tidak mengurangi apa pun.
- **Senam menunggu anak.** Kalau pose kunci belum tercapai saat langkahnya selesai, senam berhenti di situ: kakak senam menahan pose, bintang tetap menyala, tulisan "Kakak tunggu ya!" muncul, dan aba-aba gerakan diulang setiap 3 detik (`KreasiGame.Remind`). Begitu pose tercapai, senam lanjut. Kalau sampai 10 detik (`KreasiGame.MaxWait`) belum tercapai, senam lanjut tanpa bintang, supaya gerakan yang belum bisa dilakukan anak tidak menghentikan senam. Selama menunggu, waktu permainan juga berhenti.

## Template gerakan

Satu gerakan adalah satu **siklus pose kunci** yang diulang selama balok berlangsung. Contohnya *Angkat tangan kanan* = 2 ketukan tangan di atas, lalu 2 ketukan berdiri; dalam 8 ketukan siklus ini terjadi dua kali. *Tangan di pinggang* ditahan sepanjang balok.

Pose ditulis dalam **satuan badan**: titik nol di tengah pinggul, x ke kanan layar, y ke atas, 1 = panjang badan (pinggul ke bahu). Dengan begitu anak yang tinggi, pendek, dekat, atau jauh dari kamera diperlakukan sama. Kiri dan kanan adalah sisi anak sendiri. Layar dicerminkan, jadi tangan kanan anak tampil di kanan layar, sama seperti figur kakak senam.

Gerakan kiri dibuat otomatis dengan **mencerminkan** gerakan kanan, termasuk aturannya.

| Gerakan | Ketukan bawaan | Aturan (satuan badan) |
|---|---|---|
| Angkat dua tangan | 8 (2 naik, 2 turun) | kedua pergelangan tangan di atas 1,35 (setinggi kepala) |
| Angkat tangan kanan / kiri | 8 | pergelangan tangan sisi itu di atas 1,35 |
| Rentangkan tangan | 8 | kedua pergelangan lebih dari 0,95 ke samping, tinggi 0,5–1,5 |
| Tangan di pinggang | 4 (ditahan) | pergelangan dekat pinggul, siku minimal 0,18 lebih ke luar dari pergelangan |
| Tepuk tangan | 8 (1 tepuk, 1 buka) | jarak kedua pergelangan kurang dari 0,3, di atas 0,3 |
| Angkat lutut kanan / kiri | 8 | lutut sisi itu 0,28 lebih tinggi dari lutut lain |
| Jalan di tempat | 8 (kiri, kanan bergantian) | lutut **mana saja** 0,2 lebih tinggi dari lutut lain, atau mata kaki mana saja 0,24 lebih tinggi dari mata kaki lain. Sisi kaki tidak dinilai, karena anak sering meniru seperti bercermin dan model pose kadang tertukar kaki kiri dan kanan |
| Langkah ke kanan / kiri | 8 | mata kaki sisi itu lebih dari 0,55 dari tengah pinggul saat berdiri |
| Jongkok | 8 | pinggul turun lebih dari 0,3 dari tinggi berdiri |
| Lompat | 4 (1 lompat, 1 mendarat) | pinggul naik lebih dari 0,18 dan mata kaki ikut naik |
| Tengok kanan / kiri | 4 | hidung lebih dari 0,16 ke sisi itu dari tengah bahu |

Aturan lengan, kepala, dan lutut diukur dari pinggul dan bahu **saat ini**. Langkah, jongkok, dan lompat diukur dari badan **saat kalibrasi**, karena gerakan ini memindahkan pinggul.

## Penilaian

- Pose kunci dibuka sejak langkahnya dimulai. Kalau belum tercapai saat langkahnya selesai, senam menunggu (lihat di atas), jadi anak yang terlambat tetap dihitung.
- Dengan model pose, aturan harus benar pada **2 frame pose berturut-turut** (`KreasiGame.Hold`), supaya getaran titik pose tidak dihitung sebagai gerakan.
- Tanpa model pose, gerak kamera di tempat bintang dihitung (seperti permainan lain). Ini tetap bisa dimainkan, tetapi tidak membedakan gerakan dengan tepat.

Uji di luar Unity (aturan dan timeline dijalankan dengan pose buatan, model pose diganti pose figur):

- anak berdiri diam dengan getaran titik ±0,01 layar selama 2000 frame: tidak ada pose yang terhitung;
- anak meniru kakak senam dengan telat 0,3–0,5 detik plus getaran: semua pose kunci tercapai pada Senam Pagi (25), Senam Lompat (26), dan rangkaian semua gerakan pada tempo 130 (16).

Batasnya: getaran ±0,015 kadang memicu *Tengok* selama satu frame (tidak sampai dua frame berturut-turut). Tengok memakai posisi hidung saja, jadi gerakan ini yang paling peka terhadap getaran.

## Menambah gerakan baru (developer)

Tambahkan satu baris di `KreasiMoves.Build()` (`SenamKreasi.cs`):

1. Tulis pose kunci dengan `KreasiPose.With(...)`, cukup sendi yang berubah dari pose berdiri.
2. Tulis aturan sebagai fungsi `KreasiReading -> bool` untuk sisi kanan, dengan ambang dalam satuan badan.
3. Susun siklusnya dengan `Pose(ketukan, pose, aturan, sendi aktif...)` dan `Rest(ketukan)`.
4. Untuk versi kiri, panggil `.Mirror(id, nama, aba-aba)`.

Tes `EveryMoveIsReachedByItsOwnPoseAndNotByStanding` otomatis memeriksa gerakan baru: pose kuncinya sendiri harus memenuhi aturan, dan pose berdiri tidak boleh memenuhinya.

## Format file

```json
{
    "id": "20261127-101500-123",
    "name": "Senam Kelas A",
    "bpm": 90,
    "blocks": [
        { "move": "angkat-dua", "beats": 8 },
        { "move": "jalan", "beats": 8 }
    ]
}
```

`move` adalah id gerakan dari tabel di atas (`angkat-dua`, `angkat-kanan`, `angkat-kiri`, `rentang`, `pinggang`, `tepuk`, `lutut-kanan`, `lutut-kiri`, `jalan`, `langkah-kanan`, `langkah-kiri`, `jongkok`, `lompat`, `tengok-kanan`, `tengok-kiri`).
