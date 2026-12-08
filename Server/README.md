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

## Windows ilovasi (EXE)

Windows x64 desktop ilovani bitta mustaqil EXE qilib repository ildizidan publish qiling:

```powershell
dotnet publish .\Mosy_proekt_2.csproj -f net11.0-windows10.0.19041.0 -c Release -r win-x64 --self-contained true -p:WindowsPackageType=None -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishDir=".\Mosy Agentlik EXE\"
```

Natija `Mosy Agentlik EXE` papkasida bitta EXE bo'ladi; `Mosy_proekt_2.pdb` kabi debug fayllari tarqatish uchun kerak emas. Android va Windows buildlarida bir xil server API manzili ishlatiladi; foydalanuvchilar o'z qurilmasiga mos ilovani tanlaydi. Windows build, fayl topshirish va admin tasdig'ining server sinxronizatsiyasini o'z-o'zidan qo'shmaydi.

## Android ilovasini yangilash

Android foydalanuvchisi avval yangilash tugmasi mavjud bo'lgan APKni qo'lda o'rnatishi kerak; eski APKga bu imkoniyat avtomatik qo'shilmaydi. Keyingi reliz uchun bir xil Android package ID va **ayni bir xil maxfiy signing kaliti** saqlanishi hamda `ApplicationVersion` har safar oshirilishi shart. Mavjud demo APK debug kaliti bilan imzolangan; bu ishlab chiqarish uchun tavsiya etilmaydi. Boshqa kalitga o'tilganda Android eski versiya ustidan o'rnatmaydi; eski ilovani o'chirish lokal ma'lumotlarni yo'qotishi mumkin.

1. Yangi imzolangan APKni doimiy HTTPS xotiraga (masalan, GitHub Release asset) joylang. Render Free fayl tizimi qayta deploy paytida o'chadi, unga yuklangan APKga tayanmang. GitHub release URL va redirectlar mijozdagi ruxsat etilgan hostlarga mos bo'lishi kerak.
2. APK uchun `Get-FileHash -Algorithm SHA256 -LiteralPath 'APK_MANZILI'` bilan SHA-256 qiymatini hisoblang.
3. Render Environment bo'limida `AppUpdate__VersionCode`, `AppUpdate__VersionName`, `AppUpdate__ApkUrl`, `AppUpdate__Sha256` qiymatlarini bitta relizga mos holda kiriting va deploy qiling. Misol: kod `3`, nom `1.2`, HTTPS release asset havolasi va shu faylning 64 belgili SHA-256 qiymati. Sozlama bo'lmasa `/app-update` 204 qaytaradi; noto'g'ri bo'lsa 503 qaytaradi.
4. Foydalanuvchi `Yangilanish` tugmasini bosib tasdiqlaydi; Android birinchi marta ilovadan o'rnatishga ruxsat so'rashi mumkin. Ruxsatdan qaytgach tugmani yana bosish kerak. APK yuklangach Android o'rnatish oynasida foydalanuvchi yana tasdiqlaydi. O'rnatish yashirin yoki avtomatik emas. SHA-256 faqat ma'lumot va fayl mosligini tekshiradi; Android mavjud ilova imzosi va package ID mosligini tekshiradi.

Real qurilmada yuklash, o'rnatish ruxsati va eski versiya ustiga o'rnatish hali sinovdan o'tmagan. Yangilash tizimi topshiriqlarni sinxronlamaydi yoki fon bildirishnomalarini yoqmaydi.

## Hisob va topshiriq API'lari (tajriba bosqichi)

Hisob va topshiriq API'lari standart holatda o'chirilgan va 503 qaytaradi; faqat ajratilgan test muhitida `ExperimentalAuth__Enabled=true` bilan yoqilishi mumkin. Ularni internetga ochiq ishlab chiqarish xizmatida yoqmang.

`schema.sql` hisob, bir martalik taklif va sessiya jadvallarini yaratish uchun mo'ljallangan. Uni faqat maxsus test PostgreSQL bazasida, mavjud ma'lumotlarni zaxiralagandan keyin qo'llang. Jadvallarda RLS yoqilgan va hech qanday ommaviy kirish siyosati qo'shilmagan; to'g'ridan-to'g'ri PostgreSQL uchun jadval egasi yoki mos ruxsatli server roli zarur. `/ready` faqat bazaga ulanishni tekshiradi, jadval va API to'g'riligini tekshirmaydi.

`Bootstrap__Secret` environment o'zgaruvchisiga kamida 32 belgili tasodifiy maxfiy qiymat berilganda `POST /api/auth/bootstrap` birinchi adminni yaratishi mumkin. JSON: `name`, `phone` (davlat kodi bilan faqat raqamlar), `password`, `secret`. Admin yaratilgach bu environment qiymatini olib tashlang. Hech qachon uni, parolni, sessiya tokenini yoki taklif kodini GitHub'ga yoki chatga yubormang. Bazada faqat bir admin bo'lishi uchun cheklov bor.

`POST /api/auth/login` (`phone`, `password`) sessiya tokenini qaytaradi; keyingi so'rovlar uni `Authorization: Bearer <token>` sarlavhasida yuboradi. Admin `POST /api/auth/invites` orqali 24 soatlik bir martalik kod oladi. Xodim `POST /api/auth/register` ga `name`, `phone`, `password`, `inviteCode`, `mfy`, `email`, `telegramUsername` yuboradi (ixtiyoriy maydonlar uchun bo'sh satr). `GET /api/auth/me` sessiyani tekshiradi; `POST /api/auth/logout` uni bekor qiladi. Sessiya 30 kun amal qiladi. Faqat HTTPS orqali foydalaning.

Kirishga oid urinishlar server nusxasi bo'yicha daqiqasiga 30 ta bilan cheklangan; bu ko'p nusxali yoki haqiqiy internet xizmati uchun yetarli himoya emas. Joriy qurilma ichidagi hisoblar serverga avtomatik ko'chmaydi. Ularni ushbu API bilan almashtirishdan oldin migratsiya va foydalanuvchilarni qayta tasdiqlashni ishlab chiqish kerak.

Topshiriq API'sining dastlabki qismida admin xodimlarni ID bo'yicha tanlab, topshiriq yaratishi, tahrirlashi va o'chirishi mumkin; xodim faqat o'ziga biriktirilgan topshiriqlarni ko'radi. MAUI ilovasi serverdan kirish, xodimlar va topshiriqlarni olish hamda topshiriq yaratishni ulaydi. Tahrirda `version` mos kelmasa 409 qaytariladi. Fayl topshirish, ijro holatlari va ikki qurilmali sinov hali mavjud emas; PostgreSQL bilan test qilinmagan.

## Keyingi talab qilinadigan ishlar

PostgreSQL bilan hisob/taklif/sessiya va topshiriqlar API'sini sinash va himoyasini kuchaytirish, hisobot va ijro holatlari API'si, fayl yuklash/o'chirish va huquqlar, MAUI sinxronizatsiyasi, Android fon bildirishnomalari, parol tiklash hamda ikkita qurilmada sinov hali bajarilmagan. `/health` yoki `/ready` muvaffaqiyatli bo'lishi bu funksiyalar tayyorligini anglatmaydi.
