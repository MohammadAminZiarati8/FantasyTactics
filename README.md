# Fantasy Tactics

برای ادامهٔ کار از [برنامهٔ ساخت](Docs/Implementation-Plan-FA.md) و [سند طراحی بازی](Docs/GDD-FA.md) شروع کن. تصمیم ۲۱۸ معماری پروژه را توضیح می‌دهد.

## اجرای پروژه

در Unity Hub پوشهٔ [Client](Client/) را با Unity `6000.3.23f1` باز کن. برای کار روی قواعد و تست‌ها بدون اجرای Unity، فایل [FantasyTactics.slnx](FantasyTactics.slnx) را با .NET SDK 10 باز کن.

| مسیر | کاربرد |
| --- | --- |
| [Client/Assets/Game/Runtime](Client/Assets/Game/Runtime/) | کد بازی و تعریف وابستگی‌های ماژول‌ها |
| [Client/Assets/Game/Tests/EditMode](Client/Assets/Game/Tests/EditMode/) | تست‌های مشترک Unity و دات‌نت |
| [DotNet](DotNet/) | پروژه‌هایی که همان فایل‌های C# کلاینت را کامپایل می‌کنند |
| [Content](Content/) | فایل‌های مرجع میدان‌های کمپین و پیشرفت حساب |
| [Docs](Docs/) | طراحی، [داستان](Docs/Campaign-Story-FA.md)، [پژوهش‌ها](Docs/Research/) و [گزارش‌ها](Docs/Reports/) |
| [Art](Art/) | مرجع‌های بصری شخصیت‌ها و محیط‌ها |
| [Prototypes](Prototypes/) | [نقشه](Prototypes/Campaign/Campaign-Map-FA.html)، [میدان‌ها](Prototypes/Campaign/Campaign-Fields-FA.html)، [اقتصاد](Prototypes/Economy/Monetization-Lab-FA.html) و نمونه‌های آرشیوی |
| [Tools](Tools/) | اعتبارسنجی داده و تولید گزارش |
| `Artifacts/` | گزارش اجرای محلی و خروجی‌های موقت خارج از کنترل نسخه |

## مرزهای کد

[Rules](Client/Assets/Game/Runtime/Rules/) شامل منطق میدان، حرکت، سلامت و سپر است. `Rules` و `App` از Unity مستقل‌اند. `App` به `Rules` وابسته است. `View` برای نمایش و `Adapters` برای ارتباط با سرویس‌ها هر دو به `App` وابسته‌اند. `Bootstrap` این بخش‌ها را به هم وصل می‌کند. در حال حاضر فقط `Rules` و تست‌های آن کد دارند. برای چهار ماژول دیگر فایل‌های `.asmdef` وابستگی‌ها را تعریف می‌کنند.

## انتخاب تست‌ها

از ریشهٔ پروژه، فرمان اول تغییرات را با آخرین اجرای موفق محلی مقایسه می‌کند و تست‌های مرتبط را اجرا می‌کند. فرمان دوم فقط برنامهٔ اجرا را نشان می‌دهد.

```powershell
python Tools/run_tests.py
python Tools/run_tests.py --plan
```

| تغییر | بررسی خودکار |
| --- | --- |
| سلامت و شیلد در `Rules/Combat` | `Combat` |
| `Movement.cs` | `Movement` شامل حرکت مرحلهٔ آموزشی |
| `Battlefield.cs` و قواعد مشترک میدان | `Board` شامل حرکت، دید و کمپین |
| [میدان‌های کمپین](Content/Campaign-Fields.json) | `Campaign`، چیدمان و پیشرفت حساب |
| [پیشرفت حساب](Content/Account-Progression.json) | محاسبهٔ سطح‌ها و سناریوهای پیشرفت |
| مستندات یا فایل‌های مرجع هنری | تست خودکار بازی اجرا نمی‌شود |

مبنای محلی در `Artifacts/Tests/last-passed.json` است و به Git وابسته نیست. اجرای اول، مبنای خراب، تغییر زیرساخت یا ورودی رصدشده با اثر نامشخص، همهٔ بررسی‌های محلی را اجرا می‌کند. اگر تستی شکست بخورد یا فایل‌ها حین اجرا تغییر کنند، مبنا حفظ می‌شود. در صورت نبود تغییر، ابزاری اجرا نمی‌شود.

برای تکرار تست یک بخش، مسیر فایل‌ها را بده. `--changed` و `--plan` مبنا را تغییر نمی‌دهند. پیش از ادغام یا انتشار، از `--full` برای اجرای کامل دات‌نت، اعتبارسنجی محتوا و آزمون خود ابزار استفاده کن.

```powershell
python Tools/run_tests.py --changed Client/Assets/Game/Runtime/Rules/Combat/Vitals.cs
python Tools/run_tests.py --full
```

انتخاب بر اساس مسیر فایل‌ها و دسته‌های NUnit است. هنگام افزودن یک سیستم یا وابستگی، دستهٔ تست‌های وابسته، مسیرهای رصدشده و نگاشت [ابزار اجرا](Tools/run_tests.py) را با [آزمون انتخاب](Tools/test_selection.py) به‌روز کن. تست مشترک می‌تواند چند دسته داشته باشد.

### Unity و دستگاه

برای تغییرات وابسته به ویرایشگر یا اسمبلی‌ها، پروژهٔ `Client` را در Unity باز کن و دستهٔ مربوط را هم بررسی کن. فرمان اول نمونهٔ اجرای یک دسته است. فرمان دوم همهٔ تست‌های قواعد را در Edit Mode اجرا می‌کند.

```powershell
unity command --project-path ./Client test run --mode editor --filter-type category --filter Movement
unity command --project-path ./Client test run --mode editor --filter-type assembly --filter Game.Rules.Tests
```

اجرای Unity، بازبینی صحنه و رابط کاربری و آزمون IL2CPP روی گوشی جدا از بررسی‌های محلی‌اند.

### بازسازی خروجی‌های محتوا

پس از تغییر [میدان‌ها](Content/Campaign-Fields.json)، فرمان اول پیش‌نمایش آفلاین را به‌روز می‌کند. پس از تغییر [پیشرفت حساب](Content/Account-Progression.json)، فرمان دوم جدول سطح‌ها را بازسازی می‌کند.

```powershell
python -B -X utf8 Tools/check_fields.py --sync
python -B -X utf8 Tools/check_progression.py --csv Docs/Reports/Account-Progression.csv
```
