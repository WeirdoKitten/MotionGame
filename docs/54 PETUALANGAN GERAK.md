# Petualangan Gerak (editor level)

Petualangan Gerak adalah kartu keenam di menu misi. Isinya **level** yang disusun dari **blok permainan**. Setiap blok memakai salah satu dari empat permainan (Catch the Star, Follow the Line, Avoid the Rock, Jump & Duck) dengan **tingkat** (Mudah, Sedang, Sulit) dan **jumlah** (berapa bintang, garis, gelombang batu, atau rintangan). Isi blok dibuat oleh permainan. Guru tidak menaruh apa pun satu per satu, dan tidak perlu video.

Ini tahap 1 dari Konsep C. Blok campuran (beberapa permainan di satu layar) dan laporan capaian per indikator menyusul di tahap berikutnya.

Kode:
- `MotionMechanics.cs`: mekanik permainan yang bisa diatur (`StarMechanic`, `LineMechanic`, `RockMechanic`).
- `JumpDuckGame.cs`: `JumpDuckMechanic`.
- `MotionLevels.cs`: daftar blok, data level, penyimpanan, dan `LevelGame`.
- `LevelStudio.cs`: peta level dan editor.
- Tes: `Tests/PlayMode/LevelPlayTests.cs`.

Selain blok pola, ada blok **Gerakan Rekaman**: gerakan yang direkam guru dengan kamera menjadi bintang, batu, dan rintangan. Penjelasannya ada di [docs/55](55%20REKAM%20GERAKAN.md).

## Cara memakai (guru / orang tua)

1. Di menu misi pilih kartu **Petualangan Gerak**. Muncul **peta level**:
   - Di atas ada level bawaan 1 sampai 10, dari mudah ke sulit, dalam dua baris. Level 1 terbuka sejak awal, dan level berikutnya terbuka setelah level sebelumnya selesai dimainkan. Di bawah setiap level tertulis bintang terbaik, ditambah "Diubah" kalau isinya sudah diubah guru.
   - Mengetuk sebuah level membuka panel berisi isi level (blok, tingkat, jumlah) dan tombol **Mainkan**, **Ubah**, dan **Kembalikan ke bawaan** (hanya muncul kalau level sudah diubah, dan perlu diketuk dua kali). Level yang masih terkunci tetap bisa diubah, tetapi belum bisa dimainkan.
   - Di bawah peta ada tombol **Level buatanku (jumlah)**, **Rekam gerakan** (lihat [docs/55](55%20REKAM%20GERAKAN.md)), dan **Buat level baru**. Level buatanku punya layar sendiri yang menampilkan semua level buatan guru (jumlahnya tidak dibatasi, dan daftarnya bisa di-scroll), dengan tombol Mainkan, Ubah, dan Hapus.
2. **Buat level baru**, atau **Ubah** level bawaan maupun level buatan sendiri.
3. Di layar editor:
   - Ketuk blok di kotak kiri atas. Blok masuk ke **Urutan level** setelah blok yang sedang dipilih, dengan tingkat yang sama seperti blok itu (Sedang kalau level masih kosong).
   - Ketuk kartu di urutan untuk memilihnya. Panel kanan menjelaskan apa yang dilakukan anak, lalu mengatur **Tingkat** (Mudah, Sedang, Sulit) dan **Jumlah** (3–20).
   - **Geser kiri/kanan**, **Salin**, atau **Hapus** blok yang dipilih.
   - Perkiraan lama level tampil di atas.
   - **Simpan**, lalu **Mainkan**.

Level tersimpan sebagai file JSON di `Application.persistentDataPath/level-gerak/`. Bintang terbaik disimpan di `PlayerPrefs` (`level-gerak/<id>`).

**Mengubah level bawaan.** Level bawaan yang diubah langsung menggantikan level aslinya di peta, dengan nomor yang sama. Urutan peta, sistem buka kunci, dan bintang terbaiknya tetap. Ubahan disimpan terpisah di `level-gerak/bawaan/contoh-<nomor>.json`, sedangkan isi aslinya di kode (`LevelLibrary.Defaults()`) tidak pernah berubah. "Kembalikan ke bawaan" cukup menghapus file ubahan itu. Level bawaan tidak bisa dihapus.

## Saat dimainkan

- Kalibrasinya sama dengan permainan lain dan hanya dilakukan sekali di awal level.
- Sebelum setiap blok, layar menampilkan **"Bagian 2 dari 4, Hindari Batu"** selama 2,5 detik (`LevelGame.IntroTime`). Latar berganti sesuai permainan blok itu, dan petunjuknya muncul di atas.
- Blok selesai setelah semua isinya selesai: bintang tertangkap atau hilang, garis selesai atau dilewati, batu atau rintangan sampai.
- Bar waktu di atas menunjukkan sudah sejauh mana level berjalan.
- Bintang dari semua blok dijumlahkan. Level yang selesai dimainkan dicatat di peta.
- Di blok bintang dan garis, hanya tangan dan kaki yang dihitung. Di blok batu dan lompat/merunduk, seluruh badan dihitung.

## Blok

| Blok | Permainan | Yang dilakukan anak | Satuan |
|---|---|---|---|
| Bintang Tangan | Catch the Star | menjangkau bintang di samping dan di atas kepala | bintang |
| Bintang Kaki | Catch the Star | menyentuh bintang di lantai, di samping kaki | bintang |
| Bintang Tangan & Kaki | Catch the Star | campuran (pola permainan aslinya) | bintang |
| Ikuti Garis | Follow the Line | mengikuti bintang pemandu sampai ujung garis | garis |
| Hindari Batu | Avoid the Rock | bergeser ke jalur aman (acak) | gelombang batu |
| Batu Zigzag | Avoid the Rock | jalur aman bergantian kiri dan kanan, jadi anak bergeser jauh | gelombang batu |
| Lompat | Jump & Duck | melompati kayu | kayu |
| Merunduk | Jump & Duck | merunduk di bawah batu gantung | batu gantung |
| Lompat & Merunduk | Jump & Duck | campuran (pola permainan aslinya) | rintangan |

## Tingkat

**Sedang** sama persis dengan permainan aslinya. Empat permainan di menu tetap dimainkan di tingkat Sedang tanpa batas jumlah, jadi tidak ada yang berubah di sana.

| Permainan | Mudah | Sedang | Sulit |
|---|---|---|---|
| Bintang | bertahan 8 dtk, membesar 1,4 dtk, jeda 0,9 dtk, jangkauan 0,08 | 6 dtk, 1,2 dtk, 0,5 dtk, 0,07 | 3,5 dtk, 0,8 dtk, 0,25 dtk, 0,06 |
| Garis | hanya garis lurus, koridor 0,1, kecepatan 0,2 | kelima bentuk bergantian, 0,08, 0,22 | zigzag, gelombang, dan busur, 0,065, 0,26 |
| Batu | sampai dalam 3,2 dtk, jeda 3,4 dtk, selalu 1 batu | 2,6 dtk, jeda 3 → 1,6 dtk, 2 batu mulai gelombang ke-5 | 2,1 dtk, jeda 2,2 → 1,4 dtk, selalu 2 batu |
| Lompat & Merunduk | sampai dalam 3 dtk, jeda 3,4 → 2,8 dtk, dinilai 0,5 dtk sebelum sampai 0,35 dtk sesudah | 2,4 dtk, 2,5 → 1,8 dtk, 0,35 / 0,25 | 2 dtk, 1,9 → 1,4 dtk, 0,3 / 0,2 |

Di dalam level, garis yang tidak selesai dilewati setelah 40, 30, atau 25 detik (Mudah, Sedang, Sulit), supaya level tidak berhenti.

## Level bawaan

Ada 10 level, dari yang paling mudah sampai yang paling sulit. Tabel di bawah adalah isi aslinya (`LevelLibrary.Defaults()`). Guru bisa mengubahnya di dalam game (lihat di atas). Susunannya mengikuti beberapa aturan:

- **Satu hal baru per level.** Level 1–5 (Mudah) masing-masing mengenalkan satu atau dua blok baru, dan blok lainnya adalah blok yang sudah dikenal. Semua 9 blok sudah muncul di level 7.
- **Tingkat naik bertahap.** Level 1–5 Mudah, level 6–8 Sedang, level 9–10 Sulit. Tidak ada level yang lebih mudah dari level sebelumnya.
- **Makin panjang sedikit demi sedikit.** Dari sekitar 40 detik sampai sekitar 2,5 menit (perkiraan editor, belum termasuk kalibrasi). Masih wajar untuk anak usia dini.
- **Ada jeda.** Blok tenang (bintang, garis) diselipkan di antara blok yang melelahkan (lompat, merunduk, batu).

| No | Nama | Tingkat | Yang baru | Isi | ± lama |
|---|---|---|---|---|---|
| 1 | Halo Bintang | Mudah | Bintang Tangan, Bintang Kaki | Bintang Tangan 5, Bintang Kaki 4 | 40 dtk |
| 2 | Geser Kiri Kanan | Mudah | Hindari Batu | Bintang Tangan 5, Hindari Batu 5 | 40 dtk |
| 3 | Lompat Kodok | Mudah | Lompat | Bintang Kaki 5, Lompat 5, Bintang Tangan 4 | 1 mnt |
| 4 | Awas Kepala | Mudah | Merunduk | Merunduk 5, Hindari Batu 5, Lompat 5 | 1 mnt |
| 5 | Jejak Bintang | Mudah | Ikuti Garis, Bintang Tangan & Kaki | Ikuti Garis 2, Bintang Tangan & Kaki 6 | 1,3 mnt |
| 6 | Sedikit Lebih Cepat | Sedang | Lompat & Merunduk | Bintang Tangan & Kaki 8, Hindari Batu 6, Lompat & Merunduk 6, Bintang Kaki 6 | 1,3 mnt |
| 7 | Batu Zigzag | Sedang | Batu Zigzag | Batu Zigzag 8, Ikuti Garis 2, Lompat & Merunduk 8, Bintang Tangan 8 | 1,8 mnt |
| 8 | Petualang Tangguh | Sedang | – | Bintang Tangan & Kaki 10, Batu Zigzag 10, Lompat & Merunduk 10, Ikuti Garis 2 | 2 mnt |
| 9 | Kilat | Sulit | – | Bintang Tangan 10, Hindari Batu 10, Lompat & Merunduk 10, Bintang Kaki 8, Merunduk 8, Ikuti Garis 2 | 2,1 mnt |
| 10 | Tantangan Besar | Sulit | – | Bintang Tangan & Kaki 12, Batu Zigzag 12, Lompat & Merunduk 12, Ikuti Garis 3, Bintang Kaki 10, Lompat & Merunduk 10 | 2,7 mnt |

Level 1 terbuka sejak awal. Level berikutnya terbuka setelah level sebelumnya selesai dimainkan, berapa pun bintangnya, supaya anak tidak tertahan. Di peta, level ditampilkan dalam dua baris berisi lima level.

## Menambah blok baru (developer)

Tambahkan satu baris di `LevelBlocks.All` (`MotionLevels.cs`): id, nama, permainan (`LevelGame.Star`, `Line`, `Rock`, atau `JumpDuck`), varian, jumlah bawaan, satuan, penjelasan, latar, dan perkiraan detik per isi untuk Mudah, Sedang, dan Sulit. Varian baru ditambahkan sebagai nilai enum di mekaniknya (`StarMechanic.Spots`, `RockMechanic.Kind`, `JumpDuckMechanic.Kind`).

## Format file

```json
{
    "id": "20261211-101500-123",
    "name": "Level Kelas A",
    "blocks": [
        { "kind": "bintang-tangan", "difficulty": 0, "count": 5 },
        { "kind": "lompat", "difficulty": 1, "count": 6 }
    ]
}
```

`difficulty`: 0 Mudah, 1 Sedang, 2 Sulit. `count`: 3–20.
