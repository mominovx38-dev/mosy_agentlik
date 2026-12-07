# Mosy server: tayyorlov bosqichi

Bu server hozircha faqat xizmatning ishlashini va PostgreSQL ulanishini tekshiradi. Ilova hali ushbu serverga ulanmagan; foydalanuvchilar, topshiriqlar, fayllar va bildirishnomalar uchun API yaratilmagan. Uni ishlab chiqarishda yoki shaxsiy ma'lumotlar bilan ishlatmang.

## Lokal tekshirish

1. .NET 10 SDK o'rnating va `Server` papkasida `dotnet run --urls http://localhost:5144` buyrug'ini ishga tushiring.
2. Brauzerda `http://localhost:5144/health` manzilini oching: javob `alive` bo'lishi kerak.
3. `http://localhost:5144/ready` ma'lumotlar bazasi sozlanmaganda 503 qaytaradi; bu xato yashirilmaganini bildiradi.
4. PostgreSQL mavjud bo'lsa, server jarayoniga `ConnectionStrings__Database` environment o'zgaruvchisini Npgsql ulanish satri sifatida bering. Masalan: `Host=...;Port=5432;Database=postgres;Username=...;Password=...;SSL Mode=VerifyFull`. Haqiqiy qiymatni faylga yoki GitHub'ga yozmang. Ulanish muvaffaqiyatli bo'lsa `/ready` 200 qaytaradi.

## GitHub va Render (faqat server tayyorlovini tekshirish)

1. GitHub'da o'zingizga tegishli private repository yarating. Parol, token, `.env`, kalit va shaxsiy ma'lumotlarni joylamang. `.gitignore` mavjud bo'lsa ham, jo'natiladigan fayllarni oldindan tekshiring.
2. Loyihani git repository sifatida ishga tushirib, fayllarni commit qiling va GitHub repository manziliga push qiling.
3. Render'da **New > Web Service** tanlang, GitHub repository'ni ulang, root directory uchun `Server`, runtime uchun Docker tanlang va free tarifni tanlang. Render `Server/Dockerfile` orqali build qiladi. Health check path: `/health`.
4. Supabase'da PostgreSQL loyihasi yarating. **Connect** bo'limida IPv4 uchun shared pooler/session ulanish ma'lumotlarini oling. Render servisining **Environment** bo'limiga `ConnectionStrings__Database` nomi bilan Npgsql formatidagi ulanish satrini kiriting. HTTPS majburiy, SSL sertifikati tekshiriladigan sozlamadan foydalaning. Bu qiymatlarni chatga, kodga yoki GitHub'ga yubormang.
5. Deploy tugagach, Render bergan HTTPS manzilga `/health` va `/ready` qo'shib tekshiring. `/ready` 503 bo'lsa baza sozlamasi va Render loglarini tekshiring; maxfiy qiymatlarni oshkor qilmang.

Render Free fayl tizimi vaqtinchalik: hujjatlarni u yerda saqlamang. Supabase'da private fayl xotirasi va foydalanuvchi huquqlarini tekshirish kerak; bu hali amalga oshirilmagan. Free tarif cheklovlari va zaxira nusxalari uchun [Render](https://render.com/docs/free) va [Supabase](https://supabase.com/pricing) shartlarini tekshiring.

## Keyingi talab qilinadigan ishlar

Xavfsiz admin yaratish va sessiyalar, xodim takliflari, topshiriqlar va hisobotlar API'si, fayl yuklash/o'chirish va huquqlar, MAUI sinxronizatsiyasi, Android fon bildirishnomalari, parol tiklash hamda ikkita qurilmada sinov hali bajarilmagan. `/health` yoki `/ready` muvaffaqiyatli bo'lishi bu funksiyalar tayyorligini anglatmaydi.
