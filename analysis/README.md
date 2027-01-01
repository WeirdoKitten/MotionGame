# Analisis eksperimen One Euro

Folder ini berisi skrip Python untuk mengolah rekaman eksperimen (proposal bab III.7). Setiap rekaman dari
game diputar ulang lewat semua filter, dengan input mentah yang sama untuk setiap filter. Dari situ dihitung jitter,
tambahan lag, dan uji Wilcoxon.

## Yang dibutuhkan

- [uv](https://docs.astral.sh/uv/). Skripnya membawa daftar dependensi sendiri (hanya numpy), jadi tidak perlu
  membuat virtualenv secara manual.

## Cara pakai

1. Ambil file CSV rekaman dari HP. Ini file mode **Rekaman berskrip**, bernama
   `<peserta>_rekaman-berskrip_*.csv`. Masukkan semuanya ke satu folder, misalnya `data/`.
2. Jalankan:

   ```
   uv run analysis/analyze.py data/ --out hasil/
   ```

   Pilihan:
   - `--primary seragam|berarah|lunak|ambang` (bawaan: `ambang`, metode usulan) menentukan perbandingan dengan One Euro asli yang
     dijadikan hipotesis utama. Perbandingan lainnya tetap dihitung dan ditandai sebagai eksploratif.
   - `--quick` memakai grid parameter kecil, untuk cek cepat saja.
3. Hasilnya ada di `hasil/`:
   - `summary.md`: semua tabel, yaitu:
     - jitter dan lag per filter untuk batas lag 75, 100, dan 125 ms;
     - D dan persen penurunan (median, min, maks), dengan p Wilcoxon;
     - tabel per orientasi dan per tulang;
     - kepekaan terhadap k = 0,5/1/2;
     - perbandingan kalibrasi T-pose dengan kalibrasi per orientasi.
   - `grid_results.csv`: angka setiap peserta untuk setiap setelan parameter.
   - `selected.csv`: setelan yang terpilih pada tiap lipatan leave-one-participant-out.
   - `quality.csv`: porsi data yang hilang di setiap segmen. Segmen yang lebih dari 10% datanya hilang tidak
     dipakai.

## Filter yang dibandingkan

- **asli**: One Euro biasa pada x, y, z, lalu dinormalkan.
- **singgung**: One Euro pada bidang singgung bola arah, tanpa model noise (k = 0).
- **seragam**: seperti singgung, tetapi ambang kecepatannya memakai noise hasil kalibrasi yang dirata-rata.
- **berarah**: kekuatan filter dibagi per sumbu sesuai noise sumbu itu (γ = 1), dan ambang kecepatannya juga per
  sumbu.
- **berarah lunak**: batas frekuensi dasar sumbu *i* adalah fmin·(σ_rata/σ_i)^γ, dan ambang kecepatannya memakai
  σ_rata. γ ikut disetel dari {0; 0,25; 0,5; 0,75; 1}. Karena γ = 0 sama persis dengan seragam, varian ini tidak
  mungkin lebih buruk dari seragam pada data penyetelan.
- **ambang lunak**: ambang kecepatan sumbu *i* adalah σ_rata·(σ_i/σ_rata)^λ, sehingga λ = 0 memakai σ_rata
  (seperti seragam) dan λ = 1 memakai σ_i (seperti berarah). λ disetel dari {0; 0,25; 0,5; 0,75; 1}, dan
  pembagian batas dasar γ dari {0; 1}. Karena seragam (γ = 0, λ = 0) dan berarah (γ = 1, λ = 1) termasuk di
  dalamnya, varian ini tidak mungkin lebih buruk dari keduanya pada data penyetelan.

## Cara menghitung, singkatnya

- **Jitter (Pers. III.5)**: rata-rata kuadrat sudut (RMS) antara arah tulang dan arah rata-ratanya, dihitung pada
  segmen diam. Dua detik pertama tiap segmen dibuang.
- **Tambahan lag (Pers. III.6)**: besar geseran waktu yang membuat arah hasil filter paling mirip dengan arah
  mentah. Geseran dicoba dari −100 sampai 600 ms dengan langkah 5 ms, dan diukur pada tiga segmen ayunan. Lag
  sebuah filter diambil dari ayunan yang paling besar lagnya.
- **Memilih setelan**: untuk tiap peserta, dipilih setelan dengan jitter terkecil menurut data peserta lain,
  asalkan lag rata-rata peserta lain masih di bawah batas. Dengan cara ini setelan tidak pernah dipilih
  memakai data orang yang sedang diuji.
- **Uji**: D = J(pembanding) − J(filter). Ujinya Wilcoxon signed-rank eksak satu sisi.

## Cek tanpa data sungguhan

```
uv run analysis/make_synthetic.py /tmp/sintetis --participants 8
uv run analysis/analyze.py /tmp/sintetis --out /tmp/sintetis-hasil
```

`make_synthetic.py` membuat rekaman palsu dengan format yang sama seperti keluaran game. Gunanya hanya untuk menguji
alur analisis; angkanya **bukan** hasil penelitian.

## Tes

```
uv run --no-project --with numpy python -m unittest discover -s analysis -v
```

- `FixtureTests` memastikan filter versi Python memberi arah yang sama dengan versi C# di game (selisih < 0,01°).
  Pembandingnya file `fixtures/filter_reference.csv`, yang ditulis oleh tes Unity
  `BoneFilterTests.ReplayReference_WritesFilterOutputsForPython`. Setiap kali filter C# diubah, jalankan
  ulang tes Unity itu, lalu salin `filter_reference.csv` dari folder cache game ke `fixtures/`.
- Tes lainnya memeriksa versi grid (banyak setelan sekaligus), uji Wilcoxon, pengukuran lag dan jitter, serta alur
  analisis dari awal sampai akhir pada data sintetis.
