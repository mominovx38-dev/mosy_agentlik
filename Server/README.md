# Mosy server: tayyorlov bosqichi

Serverda health/readiness tekshiruvlari va tajriba bosqichidagi hisob, taklif va sessiya API'si mavjud. Ilova hali ushbu API'ga ulanmagan; topshiriq va fayllar sinxronizatsiyasi mavjud emas. PostgreSQL bilan integratsiya hali tekshirilmagan. Uni ishlab chiqarishda yoki shaxsiy ma'lumotlar bilan ishlatmang.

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

## Hisob API'si (tajriba bosqichi)

Hisob API'si standart holatda o'chirilgan va 503 qaytaradi; faqat ajratilgan test muhitida `ExperimentalAuth__Enabled=true` bilan yoqilishi mumkin. Uni internetga ochiq ishlab chiqarish xizmatida yoqmang.

`schema.sql` hisob, bir martalik taklif va sessiya jadvallarini yaratish uchun mo'ljallangan. Uni faqat maxsus test PostgreSQL bazasida, mavjud ma'lumotlarni zaxiralagandan keyin qo'llang. Jadvallarda RLS yoqilgan va hech qanday ommaviy kirish siyosati qo'shilmagan; to'g'ridan-to'g'ri PostgreSQL uchun jadval egasi yoki mos ruxsatli server roli zarur. `/ready` faqat bazaga ulanishni tekshiradi, jadval va API to'g'riligini tekshirmaydi.

`Bootstrap__Secret` environment o'zgaruvchisiga kamida 32 belgili tasodifiy maxfiy qiymat berilganda `POST /api/auth/bootstrap` birinchi adminni yaratishi mumkin. JSON: `name`, `phone` (davlat kodi bilan faqat raqamlar), `password`, `secret`. Admin yaratilgach bu environment qiymatini olib tashlang. Hech qachon uni, parolni, sessiya tokenini yoki taklif kodini GitHub'ga yoki chatga yubormang. Bazada faqat bir admin bo'lishi uchun cheklov bor.

`POST /api/auth/login` (`phone`, `password`) sessiya tokenini qaytaradi; keyingi so'rovlar uni `Authorization: Bearer <token>` sarlavhasida yuboradi. Admin `POST /api/auth/invites` orqali 24 soatlik bir martalik kod oladi. Xodim `POST /api/auth/register` ga `name`, `phone`, `password`, `inviteCode`, `mfy`, `email`, `telegramUsername` yuboradi (ixtiyoriy maydonlar uchun bo'sh satr). `GET /api/auth/me` sessiyani tekshiradi; `POST /api/auth/logout` uni bekor qiladi. Sessiya 30 kun amal qiladi. Faqat HTTPS orqali foydalaning.

Kirishga oid urinishlar server nusxasi bo'yicha daqiqasiga 30 ta bilan cheklangan; bu ko'p nusxali yoki haqiqiy internet xizmati uchun yetarli himoya emas. Joriy qurilma ichidagi hisoblar serverga avtomatik ko'chmaydi. Ularni ushbu API bilan almashtirishdan oldin migratsiya va foydalanuvchilarni qayta tasdiqlashni ishlab chiqish kerak.

## Keyingi talab qilinadigan ishlar

PostgreSQL bilan hisob/taklif/sessiyalarni sinash va himoyasini kuchaytirish, topshiriqlar va hisobotlar API'si, fayl yuklash/o'chirish va huquqlar, MAUI sinxronizatsiyasi, Android fon bildirishnomalari, parol tiklash hamda ikkita qurilmada sinov hali bajarilmagan. `/health` yoki `/ready` muvaffaqiyatli bo'lishi bu funksiyalar tayyorligini anglatmaydi.
