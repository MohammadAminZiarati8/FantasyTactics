# Fantasy Tactics

برای ادامهٔ کار از [برنامهٔ ساخت](Docs/Implementation-Plan-FA.md) و [سند طراحی بازی](Docs/GDD-FA.md) شروع کن. تصمیم ۲۱۸ معماری پروژه را توضیح می‌دهد.

## اجرای پروژه

در Unity Hub پوشهٔ [Client](Client/) را با Unity `6000.3.23f1` باز کن. برای کار روی `Rules`، `App` و تست‌های مشترک بدون اجرای Unity، فایل [FantasyTactics.slnx](FantasyTactics.slnx) را با .NET SDK 10 باز کن.

برای دیدن میدان، در پنجرهٔ Project صحنهٔ [Assets/Scenes/Battle.unity](Client/Assets/Scenes/Battle.unity) را باز کن و Play را بزن. در Game View افقی باید کل میدان ۸×۸ «زیر بلوط زرین»، دو درخت، دو کنده و شش شخصیت را ببینی. آلدریک، لیرا و تورگار در D7، C7 و E7 روبه‌شمال‌اند. دو راهزن در D4 و B2 و تیرانداز در G2 روبه‌جنوب‌اند. با لمس یا کلیک کوتاه روی D5، چهار گوشهٔ خانه پس از رها کردن مشخص می‌شوند. `Battle` اولین صحنهٔ فهرست مشترک `WindowsDev` و `AndroidDev` است و `SampleScene` همچنان در فهرست می‌ماند.

| مسیر | کاربرد |
| --- | --- |
| [Client/Assets/Game/Runtime](Client/Assets/Game/Runtime/) | کد بازی و تعریف وابستگی‌های ماژول‌ها |
| [Client/Assets/Game/Tests/EditMode](Client/Assets/Game/Tests/EditMode/) | تست‌های مشترک قواعد و App و تست‌های مخصوص Unity |
| [DotNet](DotNet/) | پروژه‌هایی که همان فایل‌های C# کلاینت را کامپایل می‌کنند |
| [Content](Content/) | فایل‌های مرجع میدان‌های کمپین و پیشرفت حساب |
| [Docs](Docs/) | طراحی، [داستان](Docs/Campaign-Story-FA.md)، [پژوهش‌ها](Docs/Research/) و [گزارش‌ها](Docs/Reports/) |
| [Art](Art/) | مرجع‌های بصری شخصیت‌ها و محیط‌ها |
| [Prototypes](Prototypes/) | [نقشه](Prototypes/Campaign/Campaign-Map-FA.html)، [میدان‌ها](Prototypes/Campaign/Campaign-Fields-FA.html)، [اقتصاد](Prototypes/Economy/Monetization-Lab-FA.html) و نمونه‌های آرشیوی |
| [Tools](Tools/) | اعتبارسنجی داده و تولید گزارش |
| `Artifacts/` | گزارش اجرای محلی و خروجی‌های موقت خارج از کنترل نسخه |

## مرزهای کد

[Rules](Client/Assets/Game/Runtime/Rules/) شامل منطق میدان، حرکت، سلامت، سپر و [مولد تصادفی قابل بازپخش](Docs/Battle-Randomness-FA.md) است. [App](Client/Assets/Game/Runtime/App/) به `Rules` وابسته است. هر دو با C# 9 و `.NET Standard 2.1` مستقل از Unity کامپایل می‌شوند. `View` و `Adapters` به قراردادهای عمومی `App` دسترسی دارند. `Bootstrap` این بخش‌ها را به هم وصل می‌کند.

در `App`، سازندهٔ `BattlefieldReader` یک `IBattlefieldSource` می‌گیرد. فراخوانی `Read(id)` تعریف نسخه‌دار میدان را به `Battlefield` و `BattleSetup` در قواعد تبدیل می‌کند و `BattlefieldView` فقط‌خواندنی می‌دهد. مختصات `CellAt` صفرمبناست و شمارهٔ ردیف به سمت جنوب زیاد می‌شود. `Walkable` و `Transparent` ویژگی زمین‌اند. `TerrainId` برای زمین عادی و `Occupant` برای خانهٔ خالی برابر `null` است. [نمونهٔ حافظه‌ای](Client/Assets/Game/Tests/EditMode/App/BattlefieldReaderTests.cs) به فایل یا JSON وابسته نیست.

### کاتالوگ آزمایشی نبرد

[Battle-Catalog.json](Content/Battle-Catalog.json) نسخهٔ ۱ مشخصات موقت قهرمان‌ها و دو نوع دشمن `m1` را به شناسه‌های موجود وصل می‌کند. محل شروع نیروها همچنان از فایل میدان‌ها می‌آید. در [Rules/Cards](Client/Assets/Game/Runtime/Rules/Cards/) مقدار حمله یا شیلد و هزینه از سطح کارت خوانده می‌شوند. اولین عضو `levels` سطح ۱ است. `NormalMoveFor` برای حرکت عادی هزینهٔ همان سطح و برد شخصیت را می‌دهد. دشمن فقط با `basicMoveId` از فهرست ثابت خودش حرکت عادی دارد.

هر جایگاه `starterDeck` به یک شناسهٔ مستقل در `inventory` اشاره می‌کند. `BattleCatalog.ValidateActiveTeam` دسترسی، اندازه، سقف تکرار و مالکیت را فقط برای دسته‌های انتخاب‌شده می‌سنجد. `StarterTeam` علاوه بر آن ترکیب و کمیابی آغازین را کنترل می‌کند. برای بررسی داده از ریشه `python Tools/run_tests.py --changed Content/Battle-Catalog.json` را اجرا کن. فعلاً [خواندن JSON](Client/Assets/Game/Tests/EditMode/Rules/CatalogFixture.cs) در آزمون‌های مشترک انجام می‌شود و صحنه همچنان از `PreviewRoster` استفاده می‌کند.

### گردش کارت در نبرد

[HeroCards.Deal](Client/Assets/Game/Runtime/Rules/Cards/HeroCards.cs) کاتالوگ، دسته‌های فعال به ترتیب تیم، موجودی و `BattleRandom` همان نبرد را می‌گیرد. پس از اعتبارسنجی کل تیم، به هر نسخه به ترتیب تیم و جایگاه ذخیره‌شده یک `InstanceId` از ۱ به بعد می‌دهد. هر دسته جداگانه با روش Fisher–Yates از انتها و جریان `Shuffle` بُر می‌خورد. کارت بعدی آخرین عضو `DrawPile` است. ظرفیت `handSize` بین ۱ و اندازهٔ دسته و پیش‌فرضش ۴ است.

از نتیجه با شناسهٔ قهرمان، مثلاً `heroes["aldric"]`، دست و دسته‌های فقط‌خواندنی او را بگیر. `TryConsume(instanceId)` پس از اجرای قابلیت، نسخه را طبق `afterUse` به `Graveyard` (پیش‌فرض) یا با مقدار `Exhaust` به `Exhausted` تا پایان نبرد می‌فرستد. برای حرکت عادی `CardUse.NormalMove` را به‌عنوان آرگومان دوم بده تا نسخه همیشه به `Graveyard` برود.

`TryExchange(instanceId)` یک بار در هر نوبت فقط همان جای دست را عوض می‌کند و نسخهٔ قبلی را به `Graveyard` می‌فرستد. اگر جایگزینی در دستهٔ کشیدنی یا مصرف‌شده‌ها نباشد، تعویض رد می‌شود. با هر بار کشیدن کارت آخر، مصرف‌شده‌های همان قهرمان بلافاصله بُر می‌خورند. `EndTurn()` فقط جاهای خالی دست را تا حد امکان پر می‌کند و تعویض را برای نوبت بعد آزاد می‌کند.

### ساعت نبرد و صف نوبت‌ها

برای ساخت [TurnQueue](Client/Assets/Game/Runtime/Rules/Turns/TurnQueue.cs)، `BattleSetup` و دو فهرست مرتب `TurnParticipant` بده. ترتیب قهرمان‌ها از تیم و ترتیب دشمن‌ها از `initial` مأموریت می‌آید. برای هر نیرو شناسهٔ حضور در نبرد و `UnitDefinition.Speed` را بده. سرعت پیش‌فرض ۱۰۰ است. [آزمون m1](Client/Assets/Game/Tests/EditMode/Rules/CampaignTests.cs) دو راهزن را با شناسه‌های مستقل ثبت می‌کند. در زمان صفر نوبت‌ها از قهرمان اول شروع می‌شوند و تا پایان یکی از فهرست‌ها متناوب‌اند. پس از آن زمان آمادگی کمتر و در تساوی شمارهٔ ثبت کوچک‌تر اولویت دارد.

فقط `TryStartNext()` ساعت `Now` را به زمان آمادگی نفر اول می‌برد. اگر نوبتی باز یا صف خالی باشد، `false` برمی‌گرداند. برای ثبت زمان اقدام، سطح فعلی را به `RecordAction(card.AtLevel(level))` بده. [BattleTime](Client/Assets/Game/Runtime/Rules/Turns/BattleTime.cs) هزینهٔ `TimeCost × 100 / Speed` را با کسر ساده‌شده و `BigInteger` نگه می‌دارد. `RecordExchange()` یک بار در نوبت، هزینهٔ ثابت تعویض را بدون مصرف اقدام اضافه می‌کند. `EndTurn()` تنها در صورت صفر بودن تعداد اقدام‌ها هزینهٔ انتظار را هم می‌افزاید. پیش‌فرض هر دو هزینه ۳ است. آخرین اقدام مجاز (پیش‌فرض دومین اقدام) نوبت را خودکار می‌بندد. `Remove(id)` نوبت فعال یا ثبت‌شدهٔ همان نیرو را حذف می‌کند.

`Order` یک نسخهٔ فقط‌خواندنی از نوبت‌ها با `ReadyAt`، `RegistrationOrder` و `Remaining` می‌دهد. `PreviewAction`، `PreviewExchange` و `PreviewEnd` با فرض پایان نوبت، کنار نوبت فعال (`IsActive`) یک نوبت پیشنهادی (`IsPreview`) با همان محاسبه و ترتیب ثبت واقعی نشان می‌دهند. برای لغو، نتیجهٔ پیش‌نمایش را کنار بگذار و `Order` را بخوان. زمان‌بندی کارتی مصرف نمی‌کند و به مولد تصادفی دسترسی ندارد.

### فرمان‌های نبرد

در [Rules/Battle](Client/Assets/Game/Runtime/Rules/Battle/) به هر نبرد یک شناسهٔ یکتا بده. `BattleState` از چیدمان، کاتالوگ، دسته‌ها به ترتیب تیم، موجودی و وضعیت اولیهٔ تصادف، دست‌ها و نوبت اول را می‌سازد. کلید `Heroes` شناسهٔ حضور نیرو در میدان است. `Current` شناسهٔ نبرد، شناسهٔ نیروی فعال و شمارهٔ بازبینی را دارد. فرمان موفق بازبینی را یک واحد جلو می‌برد. فرمان ردشده در `Rejection` دلیل را می‌دهد و همان وضعیت را برمی‌گرداند.

نمونهٔ حرکت روی چیدمان `m1` با [دادهٔ آزمون](Client/Assets/Game/Tests/EditMode/Rules/BattleFixture.cs) و نخستین کارت دست آلدریک به این شکل است.

```csharp
var start = new BattleState("battle1", setup, catalog, team.Decks, team.Inventory,
    BattleRandom.FromSeed(42).Capture());
var battle = new Battle(start);
var card = start.Heroes["aldric"].Hand[0];
var move = BattleCommand.Move(start.Current, card.InstanceId, new Cell(3, 4));
var plan = battle.Select(move);
if (plan.IsValid && battle.Confirm(plan).Applied)
    battle.Execute(BattleCommand.ConfirmFacing(battle.State.Current, Facing.West));
```

- `State.Preview(command)` پرس‌وجوی مستقل است. `Select` همان پیش‌نمایش را برای تأیید انتخاب می‌کند. `Cancel()`، انتخاب دیگر یا اجرای موفق، تأیید قبلی را بی‌اعتبار می‌کند. `Execute` برای اجرای مستقیم است. مسیر حرکت شامل مبدأ است. جایگاه `QueuePosition` از ۱ و پس از خروج نوبت فعال شمرده می‌شود. `NextTurn` آمادگی پیشنهادی را با فرض پایان نوبت پس از فرمان نشان می‌دهد.
- حرکت، نسخهٔ انتخابی را به مصرف‌شده‌ها می‌فرستد. در `AwaitingFacing` هزینه ثبت شده و تنها `ConfirmFacing` مجاز است. بدون آرگومان جهت، همان پیشنهاد `PendingFacing` تأیید می‌شود. در آخرین اقدام، تکمیل دست، ثبت و شروع نوبت بعد تا این تأیید صبر می‌کنند. `new Battle(state)` از همان وضعیت در حافظه ادامه می‌دهد.
- در `MovementRules` چهار جهت پیش‌فرض است. با `directions: 8` هر قطر یک قدم است و عبور بین دو خانهٔ جانبی مسدود مجاز نیست. در `traversal` برای هر شناسهٔ حضور، مجوز عبور از خودی و دشمن را جدا بده. `null` یعنی استفاده از مقدار نبرد. `BasicMove` فقط شناسهٔ کارت حرکت پایهٔ همان نوع دشمن را می‌پذیرد.
- `TurnRules` سقف اقدام‌ها، هزینه و تأیید انتظار بازیکن و سقف انتظار دشمن را تعیین می‌کند. پیش از مصرف اقدام، `Select(BattleCommand.Wait(state.Current))` و سپس `Confirm` لازم است مگر با `confirmWait: false`. پس از مصرف اقدام، `EndTurn` مستقیم و بدون هزینهٔ اضافه است. برای دشمن، پس از احراز نبود گزینهٔ مجاز، `TurnQueue.PreviewForcedEnd` و `EndForcedTurn` زمان‌های مطلق پایان بازیابی را می‌گیرند. بررسی همهٔ گزینه‌های دشمن و نگهداری بازیابی جداست.
- برای `Exchange` شناسهٔ نسخه‌ها را به ترتیب جایگزینی بده. `exchangeCost`، `exchangeActions`، `maxExchanges` و `maxCardsPerExchange` مستقل‌اند و پیش‌فرض آن‌ها به‌ترتیب ۳، ۰، ۱ و ۱ است. سهمیه و هزینه برای کل تعویض محاسبه می‌شوند. حرکت و تعویض، اثر کارت را اجرا نمی‌کنند.

#### ضربه، شیلد و پایان نبرد

برای اجرای قابلیت اصلی، `BattleCommand.PlayCard(state.Current, instanceId, targetId)` را با شناسهٔ همان نسخه در دست بده. `BattleCommand.EnemyCard(state.Current, cardId, targetId)` کارت را از فهرست ثابت نوع دشمن می‌گیرد. فهرست نسخهٔ ۱ فقط شناسه دارد و سطح اجرا ۱ است. هر دو فرمان از `TargetingRules` همان نبرد استفاده می‌کنند. در صورت `TargetingFailed` دلیل دقیق را از `Preview.TargetRejection` بخوان. تأیید جهت فقط برای حرکت است.

در [آزمون میدان اول](Client/Assets/Game/Tests/EditMode/Rules/BattleCardTests.cs) با بذر ۴۲، آلدریک هر دو کارت زیر را از بُر عادی می‌گیرد. این مثال از یک نبرد تازه شروع می‌شود.

```csharp
var battle = new Battle(start);
var step = battle.Select(BattleCommand.Move(start.Current, 5, new Cell(3, 4)));
if (battle.Confirm(step).Applied &&
    battle.Execute(BattleCommand.ConfirmFacing(battle.State.Current, Facing.North)).Applied)
{
    var cut = battle.Select(BattleCommand.PlayCard(battle.State.Current, 4, "m1_enemy_1"));
    if (cut.IsValid) battle.Confirm(cut);
}
```

حرکت با Guard شیلد نمی‌دهد. ضربهٔ Sword Cut از D5 به D4 جان راهزن را از ۶۴ به ۴۰ می‌رساند. آمادگی بعدی آلدریک در زمان ۹ ثبت می‌شود. `BattlePreview.Effects` و `BattleResult.Effects` فهرست مرتب [اثرهای قطعی](Client/Assets/Game/Runtime/Rules/Combat/ResolvedEffect.cs) را می‌دهند. در کاتالوگ فعلی هر قابلیت یک اثر با `Order` صفر دارد. `Before` و `After` وضعیت جان و شیلد هدف‌اند. جذب، آسیب واقعی، آسیب اضافه، افزایش شیلد و هدررفت جدا گزارش می‌شوند. اگر شیلد هدف پر باشد، استفادهٔ معتبر همچنان یک اقدام و هزینهٔ کارت را مصرف می‌کند.

`Setup.Participants` همهٔ شرکت‌کنندگان را با آخرین وضعیت حفظ می‌کند. `Setup.Combatants`، `Find` و اشغال خانه فقط نیروهای زنده را در نظر می‌گیرند. `leaderId` اختیاری شناسهٔ حضور قهرمان است و با خروج او تغییر نمی‌کند. در هدف نابودی، `Outcome` با خروج آخرین دشمن به `Victory` و با خروج آخرین قهرمان به `Defeat` می‌رسد. در `Completed`، صف خالی و `Active` برابر `null` است. هزینهٔ آخرین نوبت در `TurnCost` می‌ماند و دست دوباره پر نمی‌شود. در پیش‌نمایش پایانی `QueuePosition` صفر است و نوبت بعدی وجود ندارد. `Performance` نتیجه و شمار کارت‌های بازی‌شدهٔ قهرمانان و دشمنان شکست‌خورده را در همین نبرد نگه می‌دارد.

برای بازتولید گزارش گام‌به‌گام حرکت، تأیید جهت، تعویض، انتظار، اثرها و پایان نبرد، فرمان زیر را از ریشه اجرا کن. `H/D/G/X` شمار دست، کشیدنی، مصرف‌شده و خارج‌شده است. `paid` هزینهٔ انباشتهٔ نوبت اجراکننده و `cost` هزینهٔ نوبت فعال پس از فرمان است. در صف، عدد پس از `@` زمان آمادگی و عدد پس از `#` شمارهٔ ثبت است.

```powershell
dotnet test DotNet/Rules.Tests/Game.Rules.Tests.csproj -c Release --filter "Name~CommandTrace" --logger "console;verbosity=detailed" -- RunConfiguration.TreatNoTestsAsError=true
```

### اولین دست آموزشی

فقط برای اولین شروع تأییدشدهٔ `m1` در هر حساب، ورودی `firstConfirmedM1Start` را روشن کن. مرجع تأیید شروع باید پرچم و نسخهٔ تنظیمات را مشخص کند. Rules سابقه‌ای از حساب نگه نمی‌دارد. شروع ردشده یا تأییدنشده حقی مصرف نمی‌کند. برای تکرار همان شروع پذیرفته‌شده، همهٔ ورودی‌ها از جمله ترتیب تیم و جایگاه‌های دسته، نسخهٔ محتوا و وضعیت تصادف پیش از بُر را دوباره بده. در تلاش تازه پس از باخت، ترک، لغو یا تکرار مرحلهٔ تمام‌شده پرچم خاموش است. نبود ورودی، نبود تنظیمات و هر مأموریت دیگری از جمله `m2` دست عادی می‌دهد.

در [آزمون‌ها](Client/Assets/Game/Tests/EditMode/Rules/TutorialTests.cs) با همان چیدمان و کاتالوگ نمونهٔ بالا می‌توان پیشنهاد را بدون اجرای فرمان خواند.

```csharp
var config = CatalogFixture.ReadTutorial(CatalogFixture.Json("Tutorial-Opening.json"));
var accepted = new TutorialStart("m1", firstConfirmedM1Start: true, config: config);
var initial = new BattleState("battle1", setup, catalog, team.Decks, team.Inventory,
    BattleRandom.FromSeed(42).Capture(), leaderId: "lyra", tutorial: accepted);
var opening = initial.Opening;
```

[Tutorial-Opening.json](Content/Tutorial-Opening.json) با `missionId` به شناسهٔ مأموریت در [فایل میدان‌ها](Content/Campaign-Fields.json) وصل است. `version` عدد صحیح مثبت و نسخهٔ همین تنظیمات است. ترتیب آرایهٔ `candidates` اولویت را تعیین می‌کند. خواندن JSON فعلاً فقط در [مرز آزمون](Client/Assets/Game/Tests/EditMode/Rules/CatalogFixture.cs) است.

| فیلد هر گزینه | معنا |
|---|---|
| `id` | شناسهٔ پایدار و یکتا در فهرست |
| `heroId` | شناسهٔ تعریف قهرمان، اختیاری و در صورت حذف بدون محدودیت قهرمان |
| `moveCardId` و `attackCardId` | شناسهٔ پایهٔ کارت حرکت عادی و کارت ضربهٔ مستقیم نزدیک یا دور |
| `destination` | ستون با یک حرف بزرگ لاتین و ردیف از یک، مثلاً `D5` |
| `targetId` | شناسهٔ حضور دشمن در `initial` میدان |

شناسهٔ خالی، شناسهٔ تکراری گزینه، فیلد ناشناخته و قالب نادرست خانه خطای داده‌اند. در نبرد معتبر، گزینه‌ای که نسخهٔ لازم، مقصد یا هدف مجاز ندارد کنار می‌رود. اولین گزینه‌ای پذیرفته می‌شود که حرکت، تأیید جهت و ضربه از مقصد با قواعد همان نبرد مجاز باشند و نبرد پس از ضربه ادامه یابد. فهرست خالی، ظرفیت دست یا سقف اقدام کمتر از دو و نبود گزینهٔ معتبر به دست عادی و بازی آزاد می‌انجامند. اعتبارسنجی اولیهٔ چیدمان، مالکیت و دسته همیشه برقرار است.

آغازگر، قهرمان اول ترتیب تیم است. لیدر و ترتیب استقرار در انتخاب کارت نقشی ندارند. برای هر کارت اولین جایگاه معتبر دستهٔ ذخیره‌شده را بگیر. اگر دو شناسهٔ پایه یکسان‌اند، نسخهٔ دوم از جایگاه بعدی همان پایه می‌آید. پس از بُر عادی همهٔ دسته‌ها، همین دو نسخه به ابتدای دست آغازگر می‌روند، نخست حرکت و سپس ضربه. ترتیب کشیدن بقیه، شمارهٔ نسخه‌ها، دست سایر قهرمان‌ها و هر سه جریان تصادف حفظ می‌شوند. در نمونهٔ بذر ۴۲، دست عادی `a04 a05 a11 a08` است. دست آموزشی `a05 a03 a04 a11` و ترتیب کشیدن `a08 a12 a06 a01 a07 a09 a10 a02` است. عضو آخر `DrawPile` اول کشیده می‌شود.

[Opening](Client/Assets/Game/Runtime/Rules/Tutorial/TutorialOpening.cs) گزارش تغییرناپذیر آغاز نبرد است. `Requested`، `Found`، `UsedOrdinaryDeal`، `EvaluatedCount` و `Fallback` نتیجهٔ بررسی را می‌دهند. در صورت موفقیت، `Candidate`، `MovementCard`، `AttackCard` و `TargetCell` نسخه‌ها و هدف را مشخص می‌کنند. `Movement` مسیر، هزینه و جهت پیشنهادی را دارد. `Attack` پیش‌نمایش پس از تأیید جهت پیشنهادی است و `ProjectedEffect`، `Attack.ActionsRemaining` و `Attack.NextTurn` نتیجه و آمادگی با فرض پایان نوبت را نشان می‌دهند.

برای اجرای هر گام، شناسهٔ نبرد، نیرو و بازبینی را با `Current` تطبیق بده و فرمان را با وضعیت جاری دوباره پیش‌نمایش کن. خود گزارش انتخاب فعال نیست. بین حرکت و ضربه، تأیید یکی از چهار جهت با بازیکن است. برای ادامه از هر بازبینی، حتی در `AwaitingFacing`، از `new Battle(state)` استفاده کن. دست و هزینه‌ها همان وضعیت ثبت‌شده می‌مانند. تعویض، تکمیل دست، بُر مجدد و نوبت‌های بعد عادی‌اند.

از ریشه برای اجرای دستهٔ آموزش و بازتولید گزارش دست عادی، دست تضمینی، چهار جهت و گزینه‌های جایگزین این دو فرمان را اجرا کن.

```powershell
python Tools/run_tests.py --changed Content/Tutorial-Opening.json
dotnet test DotNet/Rules.Tests/Game.Rules.Tests.csproj -c Release --filter "Name~TutorialTrace" --logger "console;verbosity=detailed" -- RunConfiguration.TreatNoTestsAsError=true
```

### هدف‌گیری و جهت ایستادن

در [Rules/Targeting](Client/Assets/Game/Runtime/Rules/Targeting/) با `new TargetingQuery(setup, catalog, rules)` از چیدمان و کاتالوگ همان نبرد استفاده کن. `Combatant.Id` شناسهٔ حضور و `DefinitionId` کلید تعریف نیرو در کاتالوگ است. برای قهرمانی مثل آلدریک هر دو یکسان‌اند. برای راهزن اول، `m1_enemy_1` و `blade` را جدا بده. [آزمون m1](Client/Assets/Game/Tests/EditMode/Rules/CampaignTests.cs) اتصال این دو شناسه را نشان می‌دهد.

`ValidTargets("lyra", "quick_shot", 1)` هدف‌ها را به ترتیب استقرار می‌دهد. برای دیدن دلیل رد، `Evaluate("lyra", "quick_shot", 1, "m1_enemy_1")` را بخوان. در صورت موفقیت، `Target`، جهت بعد از استفاده، سمت حمله، فعال بودن شرط سطح کارت، مقدار نهایی اثر و عبور از شیلد در نتیجه‌اند. حمله فقط دشمن را می‌پذیرد. شیلد به هم‌تیمی و در صورت شمول فاصلهٔ صفر به خود نیرو می‌رسد. مالکیت نسخه در دست و امکان اجرای اقدام جداگانه بررسی می‌شوند. برای لغو، نتیجه را کنار بگذار.

- `TargetingRules.CheckRange` فقط هندسه و مرز میدان را می‌سنجد. الگوی نزدیک پیش‌فرض `Adjacent` هر هشت همسایه را می‌پذیرد. `Orthogonal` چهار همسایه و `StraightTwo` خانه‌های اول و دوم در چهار جهت اصلی را پوشش می‌دهند. `meleePattern` کارت جایگزین الگوی کامل نبرد است. برای `StraightTwo` صریح برد ۱ تا ۲ و برای دیگر کارت‌های نزدیک برد ۱ تا ۱ ثبت کن. حملهٔ نزدیک دید می‌خواهد.
- برای کارت دوربرد با حذف `minRange` یا `rangeMetric` مقدار تنظیمات نبرد استفاده می‌شود. پیش‌فرض ۱ و `Euclidean` است. هر دو مرز شامل‌اند. `Manhattan` و `Chebyshev` هم پشتیبانی می‌شوند. `requiresLineOfSight` مستقل از برد است. `CombatantsBlockSight` پیش‌فرض خاموش است. در هر گوشه فقط بسته بودن هر دو خانهٔ کناری دید را می‌بندد.
- `Classify` سمت ضربه را از دید مدافع می‌دهد. دو مورب عقب مجاور با `IncludeRearDiagonals` جزو پشت‌اند. در فاصلهٔ بیشتر، دهانهٔ پشت با `RearArcDegrees` از ۱ تا ۱۸۰ درجهٔ کامل تنظیم می‌شود و پیش‌فرض ۹۰ است. بخش روبه‌رو ۹۰ درجه و باقی خانه‌ها پهلو هستند. برای اثر ویژه در سطح کارت حمله، مثلاً `"directional": {"side": "Rear", "amount": 60}` یا `"directional": {"side": "Rear", "bypassShield": true}` بده. مقدار شرطی جایگزین مقدار همان سطح می‌شود.
- `facingAfterUse` برای حمله پیش‌فرض `FaceTarget` و برای شیلد `Preserve` است. `FacingRules.SuggestAfterMove(setup, turns, "aldric", destination)` از مقصد فرضی، نزدیک‌ترین دشمن زندهٔ مستقر و ثبت‌شده را با اولویت تساوی صف واقعی می‌یابد. جهت رو به هدف در هر دو کاربرد با محور غالب و در قطر با کمترین چرخش تعیین می‌شود. این پرس‌وجو مسیر حرکت را بررسی نمی‌کند.

برای بازبینی نمودارهای چهار جهت با مرکز F6 و شمال در بالای صفحه، از ریشه اجرا کن.

```powershell
dotnet test DotNet/Rules.Tests/Game.Rules.Tests.csproj -c Release --filter "Name~TargetingDiagrams|Name~M1SightForSling" --logger "console;verbosity=detailed" -- RunConfiguration.TreatNoTestsAsError=true
```

<a id="battle-session"></a>

### نشست ثبت‌شدهٔ نبرد

[نشست P17](Client/Assets/Game/Runtime/App/Session/BattleSession.cs) یک نبرد را با یک نویسنده اداره می‌کند. در Bootstrap از رشتهٔ اصلی Unity شروع کن. مثال زیر با `Game.App`، `Game.Adapters` و `Game.Bootstrap` در روشی از نوع `async Task` اجرا می‌شود. در این مثال، تأیید آغاز و مجاز بودن اولین آموزش را آزمایش‌کننده صریحاً تأمین می‌کند. صحنهٔ آزمایشی به این فرمان‌ها وصل نیست.

```csharp
var store = new InMemoryBattleStore();
var opened = await CampaignBootstrap.StartAsync(store, content =>
    content.SampleM1("battle1", 42, firstConfirmedM1Start: true));
if (opened.Status != StoreStatus.Success) return;
var session = opened.Session;
var move = session.Select(session.Current.Key.Move(5, new CellPosition(3, 4)));
if (!move.IsValid || !session.Confirm(move).Applied) return;

var resumed = BattleSession.Resume(store, "battle1");
if (resumed.Status != StoreStatus.Success) return;
session = resumed.Session;
if (!session.Execute(session.Current.Key.ConfirmFacing(Facing.North)).Applied) return;
var cut = session.Select(session.Current.Key.PlayCard(3, "m1_enemy_1"));
var result = session.Confirm(cut);
if (result.Applied)
{
    var snapshot = result.Changes.After;
    var ordered = result.Changes.Ordered;
}
```

- **ورودی آغاز** — `SampleM1` ورودی تأییدشدهٔ نمونه با دسته‌های آغازین، ترتیب Aldric، Lyra و Thorgar و لیدر Lyra است. آن را با `content.BindConfirmed(...)` عوض کن. فهرست مرتب `SavedHero` شناسهٔ حضور، شناسهٔ تعریف، جایگاه، جهت و شناسهٔ نسخهٔ هر جایگاه دسته را دارد. `OwnedCard` شناسهٔ نسخه، پایه و سطح واقعی آن را مشخص می‌کند. لیدر با شناسهٔ حضور تعیین می‌شود. چینش باید خانه‌های شروع همان میدان را پر کند. دشمنان با ترتیب و شناسهٔ حضور `initial` و تعریف `unit`، جان و جهت کاتالوگ وارد می‌شوند. `BattleSettings` اندازهٔ دست، قواعد نوبت، حرکت و هدف‌گیری را تثبیت می‌کند. نسخهٔ میدان، چیدمان، نسخهٔ کاتالوگ، تنظیمات آموزشی مرتبط، بذر و پرچم صریح در ورودی حفظ می‌شوند. تاریخچهٔ حساب و خدمت تأیید شروع خارج از این نمونه‌اند.
- **ثبت و ادامه** — `BattleSession.Create(store, input)` پس از اعتبارسنجی، پخش و ثبت موفق بازبینی صفر نشست می‌دهد. خطای داده پیش از ثبت استثنا می‌دهد. [مخزن حافظه‌ای](Client/Assets/Game/Runtime/Adapters/InMemoryBattleStore.cs) در `Create` شناسهٔ تکراری را رد می‌کند. `Read` آخرین `StoredBattle` را می‌دهد و `Commit` شناسه، بازبینی مورد انتظار و جانشین مستقیم همان وضعیت را در یک قفل می‌سنجد. `Resume` از همان مخزن، بدون پخش، محاسبهٔ دوبارهٔ پیشنهاد یا اجرای فرمان، یک نشست با انتخاب خالی می‌سازد. حالت کامل قواعد، ترتیب مناطق کارت، ثبت‌های صف، سه جریان تصادف و انتظار جهت تا زمان حیات مخزن در حافظه می‌مانند.
- **پیش‌نمایش و تأیید** — فرمان را از `Key` همان تصویر بساز. `Preview(request)` مستقل است. `Select(request)` یا `Select(preview.Request)` پیش‌نمایش تازه می‌دهد و انتخاب قبلی را باطل می‌کند. فقط خود آخرین شیء معتبر را به `Confirm` بده. `Cancel()` آن را لغو می‌کند. پرس‌وجو، انتخاب و لغو هیچ داده‌ای نمی‌نویسند و قرعه نمی‌گیرند. حرکت با کارت، قابلیت بازیکن و انتظار با تنظیم پیش‌فرض به انتخاب و تأیید نیاز دارند. برای تعویض، پایان پس از اقدام، تأیید جهت معلق و فرمان‌های مجاز دشمن می‌توان از `Execute` استفاده کرد. پس از حرکت، تا ثبت جهت فرمان دیگری پذیرفته نمی‌شود.
- **نتیجهٔ ارسال** — بررسی دوباره و اجرا روی یک `Battle` موقت انجام می‌شود. هنگام نوشتن، `Current` همان تصویر پیشین است. ثبت موفق مقدار `Applied` را `true` می‌کند، انتخاب را پاک می‌کند و دقیقاً یک بازبینی و یک `CommittedChanges` می‌دهد. رد فرمان با `Rejection` و `TargetRejection` و خطای مخزن با `Storage` مشخص می‌شود. در هر دو حالت `Changes` تهی است. `WriteFailed` انتخاب و بازبینی را حفظ می‌کند. همان ارسال را دوباره امتحان کن یا انتخاب را لغو کن. هر ارسال تازه هم باید اعتبارسنجی و ثبت شود. پس از `Conflict` یا `Missing` در ثبت، نشست قدیمی دیگر نمی‌نویسد. با `Resume` وضعیت آخر را بخوان و نبود نبرد را جداگانه مدیریت کن. برای تزریق خطای بعدی پیش از ثبت از `FailNextWrite()` استفاده کن.
- **دادهٔ نمایش** — `BattleSnapshot`، دست‌های مرتب و شمار مناطق، همهٔ شرکت‌کنندگان در `Field.Participants`، نیروهای زنده در `Field.Combatants`، اشغال، عملکرد و صف واقعی را نگه می‌دارد. `ExactTime` صورت و مخرج صحیح دارد. `ActionPreview.Order` نوبت جاری و نوبت فرضی با `IsProjected` را جدا می‌کند. `Opening` پیشنهاد تاریخی آغاز، نسخه‌ها، شناسه و بازبینی اولیه، مسیر و ضربه یا دلیل بازگشت به پخش عادی است. انتخاب و اجرای آن خودکار نیست. ترتیب پنهان کارت‌ها و وضعیت مولدها فقط در گزارش آزمون دیده می‌شوند.
- **ترتیب تغییرات** — نتیجه را یک بار به ازای شناسه و بازبینی مصرف کن. `ActorId` اجراکننده و `ActiveAfter` نفر فعال پس از ثبت است. `Before`، `Action` و `After` وضعیت دو طرف، مسیر، اثر و هزینه را می‌دهند. ترتیب `Ordered` برای موارد رخ‌داده از مصرف یا تعویض و انتقال‌های واقعی کارت آغاز می‌شود. سپس تخلیهٔ مبدأ، حرکت، اشغال، چرخش و تأیید جهت، اثرهای مرتب با تغییر شیلد پیش از جان، مرگ، حذف و آزاد شدن خانه، هزینه و عملکرد می‌آیند. پایان نبرد همین‌جا خاتمه می‌دهد. در پایان معمول نوبت، تکمیل نوبت، پر شدن دست، ثبت و آغاز نوبت بعد می‌آیند. جایگزینی و بُر در همان نقطهٔ واقعی گردش کارت گزارش می‌شوند. برای بُر فقط تعداد منتشر می‌شود. تحویل از طریق مقدار بازگشتی است و اشتراک رویداد و گزارش ماندگار ندارد.

برای بازتولید از ریشه، دو فرمان اول مسیر مستقل و گزارش دستی مقایسه با قواعد، خطا و تلاش دوباره را اجرا می‌کنند. فرمان سوم با Editor باز، مسیر تولید و بسته‌بندی را می‌سنجد. در گزارش `SessionTrace(North)` انتظار می‌رود حرکت D7 → D6 → D5 در بازبینی ۱، تأیید جهت در ۲ و ضربهٔ ۲۴ در ۳ ثبت شود. هزینهٔ ۴ و ۵، نوبت آلدریک را با شمارهٔ ثبت ۷ در زمان ۹ قرار می‌دهد.

```powershell
python Tools/run_tests.py --changed Client/Assets/Game/Runtime/App/Session/BattleSession.cs
dotnet test DotNet/App.Tests/Game.App.Tests.csproj -c Release --filter "Name~SessionTrace|Name~RecoveryTrace" --logger "console;verbosity=detailed"
unity command --project-path ./Client test run --mode editor --filter-type category --filter ContentLoad
```

### بارگذاری میدان‌های کمپین

[CampaignFiles](Client/Assets/Game/Runtime/Adapters/CampaignFiles.cs) در Editor از مسیر `Application.dataPath` به سه فایل مرجع نسخهٔ ۱ در ریشهٔ مخزن می‌رسد. `LoadAsync()` فقط [میدان‌ها](Content/Campaign-Fields.json) را برای پیش‌نمایش هر ۱۵ مرحله می‌خواند. `LoadBattleAsync()` علاوه بر آن [کاتالوگ](Content/Battle-Catalog.json) و [آموزش](Content/Tutorial-Opening.json) را با [خوانندهٔ مشترک](Client/Assets/Game/Runtime/Adapters/BattleJson.cs) می‌خواند. `Adapters` برای ساخت تعریف‌های نوع‌دار و استفادهٔ مستقیم از اعتبارسنجی کاتالوگ و دستهٔ آغازین به `Rules` ارجاع دارد. آزمون‌های قواعد و نشست از همان کد در [پروژهٔ مستقل](DotNet/Adapters/Game.Adapters.csproj) استفاده می‌کنند. قراردادهای عمومی App و وابستگی View از انواع قواعد مستقل‌اند.

[آماده‌ساز ساخت](Client/Assets/Game/Editor/CampaignBuildProcessor.cs) پیش از اولین ثبت، هر سه فایل را با همان مسیر اعتبارسنجی بررسی می‌کند. فقط همین سه مسیر را با [AddAdditionalPathToStreamingAssets](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Build.BuildPlayerContext.AddAdditionalPathToStreamingAssets.html) بدون بازنویسی زیر `StreamingAssets/Content` ثبت می‌کند. زیر `Assets` کپی نساز. نبود فایل، UTF-8 نامعتبر، فیلد ناشناخته، شناسهٔ تکراری، نسخه یا ارجاع ناسازگار ساخت را متوقف می‌کند. قانونی بودن اجرای گزینهٔ آموزشی برای دست و میدان فعلی را P16 بررسی می‌کند. مأموریت معتبر بدون تنظیم مرتبط دست عادی می‌گیرد.

در Player مسیر از `Application.streamingAssetsPath` به دست می‌آید. در Windows فایل روی دیسک است و در [Android](https://docs.unity3d.com/6000.3/Documentation/Manual/StreamingAssets.html) با `UnityWebRequest` خوانده می‌شود. در هر سه محیط [خوانندهٔ نسخهٔ ۱](Client/Assets/Game/Runtime/Adapters/CampaignContent.cs) با Newtonsoft JSON چیدمان و شروع نیروها را اعتبارسنجی می‌کند و هدف و دشواری فارسی را به شناسه‌های ثابت تبدیل می‌کند. `preview` در شروع نبرد نقشی ندارد.

در راه‌اندازی، `await CampaignBootstrap.LoadAsync(players, enemyStats)` را از رشتهٔ اصلی Unity فراخوانی کن و `BattlefieldReader` حاصل را به مصرف‌کننده بده. سپس `reader.Read("m1")` نمای میدان را از دادهٔ بارگذاری‌شده می‌سازد. فهرست مرتب بازیکنان باید برای هر جایگاه یک شناسه و `InitialStats` بدهد. تابع `enemyStats` جهت، جان و سپر را برای هر `EnemySpawn` تأمین می‌کند. مقادیر [نمونهٔ تست](Client/Assets/Game/Tests/EditMode/ContentLoad/CampaignTests.cs) آزمایشی‌اند.

### صحنه و مختصات میدان

[BattleScene](Client/Assets/Game/Runtime/Bootstrap/BattleScene.cs) با `PreviewRoster` سه شناسهٔ مرتب و مقادیر موقت جهت، جان و سپر را به مسیر بالا می‌دهد. هنگام خواندن همان میدان، نقش `bow` در `EnemySpawn.Role` مش تیرانداز را می‌گیرد و فعلاً برای سایر نقش‌های دشمن از مش راهزن استفاده می‌شود. [BattlefieldPresenter](Client/Assets/Game/Runtime/View/BattlefieldPresenter.cs) با نمای App، نگاشت شناسه به مش و شناسهٔ فعال آزمایشی، [زمین و موانع](Client/Assets/Game/Battlefield/)، شخصیت‌ها و کادر اولیهٔ دوربین را می‌سازد. در صورت خطا Console را بررسی کن. برای بازبینی میدان دیگر، پیش از Play مقدار `Battlefield Id` روی شیء `Battle` را به `s1` یا `s3` تغییر بده و پس از خروج از Play آن را به `m1` برگردان.

مبدأ محلی شیء `Battlefield` مرکز میدان است. `Cell Size` طول مثبت ضلع خانه و مقدار پیش‌فرضش ۱ است. در [BattlefieldGrid](Client/Assets/Game/Runtime/View/BattlefieldGrid.cs)، خانهٔ A1 همان `(0, 0)` در شمال‌غرب است. ستون به شرق روی `+X` و ردیف به جنوب روی `−Z` زیاد می‌شود. `CellToWorld` مرکز خانه را با تبدیل ریشه به مختصات جهان می‌برد. برای نمونه، با تنظیمات صحنه در `m1`، مرکز A1 برابر `(-3.5, 0, 3.5)` است.

`TryWorldToCell` ارتفاع محلی `Y` را کنار می‌گذارد. لبه‌های شمالی و غربی هر خانه جزو آن‌اند. مرز مشترک به خانهٔ شرقی یا جنوبی می‌رسد و لبهٔ بیرونی شرق و جنوب خارج میدان است. این تبدیل خانهٔ مسدود را هم پیدا می‌کند. برای هویت زمین، عبور، دید و اشغال از `Field.CellAt` استفاده کن. ارتفاع و برخورد هندسی در قواعد نقشی ندارند.

### دوربین و ورودی میدان

در Play Mode با یک انگشت یا دکمهٔ چپ ماوس میدان را بکش. برای زوم فاصلهٔ دو انگشت را تغییر بده یا چرخ ماوس را بچرخان. دو فلش کناری دوربین را با شیب ثابت ۴۵ درجه، هر بار ۹۰ درجه می‌چرخانند. با تغییر اندازهٔ پنجره یا جهت افقی، کادر و جای دکمه‌ها با فضای امن صفحه تنظیم می‌شوند. انتخاب خانه هنگام تغییر نما باقی می‌ماند.

روی شیء `Battle` در [BattleInput](Client/Assets/Game/Runtime/View/Input/BattleInput.cs) آستانهٔ حرکت در ارتفاع ۷۲۰ پیکسل، زمان نگه داشتن و گام چرخ ماوس قابل تنظیم‌اند. مسیر ماوس از `UI/Click` و `UI/Point` در [اکشن‌های پروژه](Client/Assets/InputSystem_Actions.inputactions) و لمس از `EnhancedTouch` است. فقط تماس کوتاه که روی همان خانه رها شود یک رویداد `CellTapped` می‌فرستد. نگه داشتن به مدت نیم ثانیه فقط `CellHeld` می‌فرستد. موقعیت منطقی `SelectedCell` از برخورد پرتو دوربین با صفحهٔ میدان و نگاشت شبکه به دست می‌آید. این انتخاب نمایشی است و حرکتی اجرا نمی‌کند.

روی شیء `Battlefield` در `Camera Settings` شیب، گام و زمان چرخش، حدود زوم، حاشیه و زمان فوکوس را تنظیم کن. در زوم نزدیک، برای آزمایش تغییر شخصیت فعال روی [BattlefieldPresenter](Client/Assets/Game/Runtime/View/BattlefieldPresenter.cs) متد `SetHighlights("m1_enemy_3")` را فراخوانی کن. اگر تیرانداز نزدیک لبه یا خارج قاب باشد، دوربین به‌اندازهٔ لازم جابه‌جا می‌شود. در میانهٔ این حرکت میدان را بکش و رها کن تا اولویت کنترل دستی را ببینی. دکمهٔ `AUTO` فوکوس خودکار را روشن یا خاموش می‌کند. در هر دو حالت `FocusOn("aldric")` آلدریک را فقط در صورت خروج از قاب به دید برمی‌گرداند.

### پیش‌نمایش آزمایشی حرکت

در Editor و Player توسعه، روی `MOVE` در پایین سمت راست بزن. در `m1` برای آلدریک با برد آزمایشی دو قدم، ۹ مقصد مجاز آبی می‌شوند. D5 را با لمس یا کلیک کوتاه انتخاب کن. فلش‌های D7 → D6 → D5، شبح آلدریک در D5 و سه چشم باز دیده می‌شوند. سپس B7 را انتخاب کن. مسیر از C7 می‌گذرد و بلوط B4 دید به راهزن B2 را می‌بندد. چشم خط‌خورده فقط به معنی انسداد خط دید از مقصد است. برد حمله و زاویهٔ دوربین در این محاسبه نقشی ندارند.

توقف روی C7 و D4 ممکن نیست. لمس مقصد نامعتبر پیش‌نمایش قبلی را حفظ می‌کند. با چرخش، کشیدن و زوم، نشانه‌ها به خانه‌های خود متصل می‌مانند. لمس دوبارهٔ مقصد چیزی اجرا نمی‌کند. با `CANCEL` به انتخاب آزاد برگرد. در تمام این مراحل آلدریک روی D7 می‌ماند.

در App، `BattlefieldView.MovementFor(id, range)` یک [پرس‌وجوی فقط‌خواندنی](Client/Assets/Game/Runtime/App/MovementQuery.cs) می‌سازد. `Destinations` توقف‌های مجاز و `TryPreview` مسیر **با مبدأ** و دید دشمنان به ترتیب فهرست را از همان وضعیت می‌دهند. رنگ و اندازهٔ خانه‌های آبی در بخش `Movement preview` روی `Battlefield` قابل تنظیم‌اند. مش و پالت شبح از شخصیت فعال گرفته می‌شوند.

### بازبینی شخصیت‌ها

در Inspector روی شیء `Battle` بخش `Preview` یکی از [مدل‌های موقت](Client/Assets/Game/Combatants/) را عوض کن. مش باید یک زیرمش، کف پا در ارتفاع صفر، روبه‌رو در جهت محلی `+Z`، ابعاد متناسب با خانهٔ واحد و UV سازگار با پالت `Colours` داشته باشد. روی `Battlefield` بخش `Combatants` شعاع، ضخامت، شفافیت و رنگ‌ها را پیش از Play تنظیم کن. مثلث لبهٔ حلقه جهت ایستادن را نشان می‌دهد. رنگ خودی سبز، دشمن قرمز و فعال زرد است.

پس از بارگذاری، روی نمونهٔ `BattlefieldPresenter` با `SetHighlights("m1_enemy_1", "m1_enemy_2")` راهزن D4 را فعال و حلقهٔ B2 را پررنگ کن. با `SetHighlights("aldric")` بررسی پایان می‌یابد و نمایش اولیه برمی‌گردد. این فراخوانی‌ها فقط نمایش را عوض می‌کنند.

پس از رسم اجسام مات، `ObstacleMask` فقط پیکسل‌های قابل دید مانع را با بیت صفر Stencil علامت می‌زند. `Silhouette` در همان پیکسل‌ها بخش پشت مانع را یک‌بار رنگ می‌کند. زمین، نشانگر و شخصیت‌ها در ماسک مانع سهمی ندارند. برای بازبینی در Editor نام دارایی فعال را با `GraphicsSettings.currentRenderPipeline.name` بررسی کن. اجرای `Mobile_RPAsset` در Editor آزمون دستگاه نیست.

## انتخاب تست‌ها

از ریشهٔ پروژه، فرمان اول تغییرات را با آخرین اجرای موفق محلی مقایسه می‌کند و تست‌های مرتبط را اجرا می‌کند. فرمان دوم فقط برنامهٔ اجرا را نشان می‌دهد.

```powershell
python Tools/run_tests.py
python Tools/run_tests.py --plan
```

| تغییر | بررسی خودکار |
| --- | --- |
| `Runtime/App/Session`، `InMemoryBattleStore.cs`، `BattleContent.cs` و فرادادهٔ مربوط | `Session` در App و `ContentLoad` در Unity. تغییر فقط در آزمون‌های نشست، `Session` را اجرا می‌کند. |
| کد قواعد نبرد، [کاتالوگ](Content/Battle-Catalog.json) و [پیشنهاد آموزش](Content/Tutorial-Opening.json) | علاوه بر دسته‌های قواعد زیر، `Session` و `ContentLoad` هم انتخاب می‌شوند. `App` تمام آزمون‌های `Session` را در بر می‌گیرد. |
| `Rules/Tutorial`، `TutorialFixture.cs`، `TutorialTests.cs`، `TutorialSelectionTests.cs`، `TutorialConfigTests.cs` یا [تنظیمات آموزش](Content/Tutorial-Opening.json) | `Tutorial` شامل اعتبار تنظیمات، پخش، پیشنهاد، اجرای نوبت و بازپخش. آزمون‌های مشترک با تغییر میدان، کاتالوگ و قواعد وابسته نیز انتخاب می‌شوند. |
| `Rules/Battle`، `BattleFixture.cs`، `BattleTests.cs`، `BattleTurnTests.cs`، `BattleCardTests.cs` یا `BattleOutcomeTests.cs` | `Battle` شامل فرمان‌ها، رد، بازپخش، تطبیق پیش‌نمایش با اجرا، خروج و نتیجهٔ نبرد |
| `Rules/Combat/ResolvedEffect.cs`، `CombatFixture.cs`، `CombatResolutionTests.cs` یا `CombatPreviewTests.cs` | `Combat` شامل بررسی اثر، هدف، هزینه، کارت، صف، شمارش عملکرد و پایان منطقی |
| `Rules/Targeting`، [TargetingTests.cs](Client/Assets/Game/Tests/EditMode/Rules/TargetingTests.cs) یا [FacingTests.cs](Client/Assets/Game/Tests/EditMode/Rules/FacingTests.cs) | `Targeting` شامل برد، دید، اثر جهت‌دار کارت، جهت پس از استفاده و پیشنهاد از مقصد |
| `Rules/Turns` یا [TurnsTests.cs](Client/Assets/Game/Tests/EditMode/Rules/TurnsTests.cs) | `Turns` شامل ساعت، صف، پیش‌نمایش، بازپخش، پیشنهاد جهت و شروع واقعی `m1` |
| سلامت و شیلد در `Rules/Combat/Vitals.cs` | `Combat` شامل آزمون‌های نوبت وابسته به نیروهای زنده و `App` |
| `Rules/Cards`، `CardsTests.cs`، `CardCyclingTests.cs`، `CatalogFixture.cs` یا [کاتالوگ نبرد](Content/Battle-Catalog.json) | `Cards` شامل اعتبارسنجی کاتالوگ، تطبیق با شروع `m1`، گردش کارت و زمان‌بندی نوبت‌ها |
| کد `Rules/Randomness` یا `RandomnessTests.cs` | `Randomness` شامل آزمون‌های مشترک گردش کارت، بازپخش بُر و عدم مصرف در پیش‌نمایش نوبت |
| `Movement.cs` | `Movement` شامل حرکت مرحلهٔ آموزشی، `App` و `BattleInput` در Unity |
| `Runtime/App/MovementQuery.cs` | `App` و `BattleInput` در Unity |
| `Battlefield.cs` و `BattleSetup.cs` | `Board` شامل حرکت، دید، کمپین و آزمون‌های صف وابسته به چیدمان، به‌علاوهٔ `App` |
| کد `Runtime/App` یا تست‌های `EditMode/App` | `App` |
| فایل پروژه یا تعریف اسمبلی App و تست‌هایش | `App` و بررسی وابستگی‌ها در آزمون ابزار انتخاب |
| [میدان‌های کمپین](Content/Campaign-Fields.json) | `Campaign`، چیدمان و پیشرفت حساب، به‌علاوهٔ `ContentLoad`، `GridView` و `BattleInput` در Unity |
| کد مشترک `Runtime/View`، `BattleCamera.cs`، صحنهٔ `Battle`، منابع `Game/Battlefield` و `Game/Combatants` و فرادادهٔ آن‌ها | آزمون ابزار انتخاب و وابستگی‌ها، سپس `GridView` و `BattleInput` و مشاهده در Play Mode |
| سایر فایل‌های ورودی در `View/Input` و `InputSystem_Actions.inputactions` | آزمون ابزار انتخاب، `BattleInput` و بررسی در Play Mode |
| تست‌های `EditMode/GridView` یا `EditMode/BattleInput` | آزمون ابزار انتخاب، دستهٔ متناظر در Unity و بررسی در Play Mode |
| [پیشرفت حساب](Content/Account-Progression.json) | محاسبهٔ سطح‌ها و سناریوهای پیشرفت |
| مستندات یا فایل‌های مرجع هنری | تست خودکار بازی اجرا نمی‌شود |

در اجرای انتخابی، دسته‌های قواعد یک‌جا روی [Game.Rules.Tests](DotNet/Rules.Tests/Game.Rules.Tests.csproj) و دستهٔ `App` یا `Session` جداگانه روی [Game.App.Tests](DotNet/App.Tests/Game.App.Tests.csproj) اجرا می‌شوند. هر پروژهٔ لازم فقط یک بار اجرا می‌شود. برای کامپایل مستقل [Game.App](DotNet/App/Game.App.csproj) از `dotnet build DotNet/App/Game.App.csproj -c Release` استفاده کن.

تغییر قراردادهای میدان در App، `Battlefield`، `BattleSetup`، `Vitals` یا کد بارگذاری و اتصال در Adapters و Bootstrap، فرمان‌های `ContentLoad`، `GridView` و `BattleInput` را هم نشان می‌دهد. برای آماده‌ساز ساخت و تست‌های خود بارگذاری، دستهٔ Unity همان `ContentLoad` است. ابزار فهرست مشترک صحنه‌ها، پروفایل‌ها و تنظیمات رندر وابسته را نیز رصد می‌کند. مبنای موفقیت محلی فقط بررسی‌های اجراشدهٔ دات‌نت و پایتون را پوشش می‌دهد. فرمان‌های Unity را جداگانه در Editor اجرا کن و نتیجه و شمار تست‌های کشف‌شده را بررسی کن. کشف صفر تست شکست است.

مبنای محلی در `Artifacts/Tests/last-passed.json` است و به Git وابسته نیست. اجرای اول، مبنای خراب، تغییر زیرساخت یا ورودی رصدشده با اثر نامشخص، همهٔ بررسی‌های محلی را اجرا می‌کند. اگر تستی شکست بخورد، هیچ تستی با فیلتر پروژه پیدا نشود یا فایل‌ها حین اجرا تغییر کنند، مبنا حفظ می‌شود. در صورت نبود تغییر، ابزاری اجرا نمی‌شود.

برای تکرار تست یک بخش، مسیر فایل‌ها را بده. `--changed` و `--plan` مبنا را تغییر نمی‌دهند. پیش از ادغام یا انتشار، از `--full` برای اجرای کامل دات‌نت، اعتبارسنجی محتوا و آزمون خود ابزار استفاده کن.

```powershell
python Tools/run_tests.py --changed Client/Assets/Game/Runtime/Rules/Combat/Vitals.cs
python Tools/run_tests.py --changed Client/Assets/Game/Runtime/App/BattlefieldReader.cs
python Tools/run_tests.py --full
```

انتخاب بر اساس مسیر فایل‌ها و دسته‌های NUnit است. هنگام افزودن یک سیستم یا وابستگی، دستهٔ تست‌های وابسته، مسیرهای رصدشده و نگاشت [ابزار اجرا](Tools/run_tests.py) را با [آزمون انتخاب](Tools/test_selection.py) به‌روز کن. تست مشترک می‌تواند چند دسته داشته باشد.

### Unity و دستگاه

برای بررسی نگاشت، ساخت و پاک‌سازی میدان و اتصال صحنه به محتوا، فرمان زیر را با Editor باز و خارج از Play Mode اجرا کن. سپس خود صحنه را در Play Mode ببین و محل موانع، مرزها و کادر را در Game View بررسی کن.

```powershell
unity command --project-path ./Client test run --mode editor --filter-type category --filter GridView
```

برای ورودی و دوربین فرمان زیر را اجرا کن. در Play Mode پیش‌نمایش D5 را در چهار نما، تغییر مقصد به B7 و لغو، حفظ انتخاب حین زوم و جابه‌جایی، قطع فوکوس خودکار و رها کردن روی میدان پس از شروع روی دکمه بیازمای.

```powershell
unity command --project-path ./Client test run --mode editor --filter-type category --filter BattleInput
```

برای تغییرات وابسته به ویرایشگر یا اسمبلی‌ها، پروژهٔ `Client` را در Unity باز کن و دستهٔ مربوط را در Edit Mode اجرا کن. برای بررسی کامل بارگذاری کمپین، هر دو فرمان زیر را اجرا کن و شمار تست‌های کشف‌شده و نتیجه را ببین.

```powershell
unity command --project-path ./Client test run --mode editor --filter-type category --filter ContentLoad
unity command --project-path ./Client test run --mode editor --filter-type category --filter Campaign
```

`ContentLoad` مسیر Editor و اجرای نوبت نمونه با Bootstrap، تبدیل به نمای App، تطبیق بایت‌های ورودی ساخت در پوشهٔ موقت و خواندن محلی با فایل و درخواست را می‌سنجد. اجرای واقعی Player و آزمون IL2CPP روی گوشی جداگانه‌اند. برای بررسی دستهٔ App یا همهٔ قواعد در Unity در صورت نیاز از فرمان‌های زیر استفاده کن.

```powershell
unity command --project-path ./Client test run --mode editor --filter-type category --filter App
unity command --project-path ./Client test run --mode editor --filter-type assembly --filter Game.Rules.Tests
```

### ساخت محلی برای Windows و Android

پروژهٔ `Client` را در نسخهٔ مشخص‌شدهٔ Unity با ماژول‌های Windows و Android باز کن، تغییرات صحنه را ذخیره کن و از Play Mode خارج شو. از ریشهٔ مخزن فرمان پلتفرم دلخواه را اجرا کن.

```powershell
python Tools/build_dev.py Windows
python Tools/build_dev.py Android
```

[ابزار ساخت](Tools/build_dev.py) از Unity CLI و Pipeline استفاده می‌کند و پروفایل `WindowsDev` یا `AndroidDev` را فعال می‌گذارد. هر دو پروفایل از [فهرست مشترک صحنه‌ها](Client/ProjectSettings/EditorBuildSettings.asset) استفاده می‌کنند. نام `Fantasy Tactics Dev` و شناسهٔ `local.fantasytactics.dev` در تنظیمات فعلی Player مخصوص توسعهٔ محلی‌اند. هر اجرا خروجی و گزارش همان پلتفرم را زیر `Artifacts/Builds/` به‌روز می‌کند.

| پروفایل | خروجی | گزارش Unity |
|---|---|---|
| WindowsDev، x64 و Mono | `Windows/FantasyTactics.exe` | `Windows.json` |
| AndroidDev، ARM64 و IL2CPP | `Android/FantasyTactics.apk` | `Android.json` |

برای بررسی Windows، فایل اجرایی را همراه پوشه‌های کنارش اجرا کن و پس از نمایش صحنه پنجره را ببند. برای Android، ابزار با SDK و OpenJDK همراه Unity، شناسه و حالت توسعه، جهت صفحه و معماری کتابخانه‌های Unity و IL2CPP را در خود APK می‌سنجد و `AndroidManifest.xml` را کنار گزارش می‌نویسد.

برای نصب تمیز، با `adb devices -l` گوشی مجاز را پیدا کن و شمارهٔ آن را جای `SERIAL` بگذار. اگر شناسه از قبل نصب است، داده‌ها را حفظ کن و نصب تازه را روی دستگاهی بدون آن بسته انجام بده.

```powershell
adb -s SERIAL install Artifacts/Builds/Android/FantasyTactics.apk
adb -s SERIAL shell wm size
```

برنامه را روی گوشی باز کن. با چرخش خودکار روشن، گوشی را ۱۸۰ درجه بچرخان و هر دو جهت افقی را ببین. با Home و بازگشت از فهرست برنامه‌ها ادامهٔ اجرا را بسنج. مدل، نسخهٔ Android، اندازهٔ صفحه و لاگ فرایند را ثبت کن.

### بازسازی خروجی‌های محتوا

پس از تغییر [میدان‌ها](Content/Campaign-Fields.json)، فرمان اول پیش‌نمایش آفلاین را به‌روز می‌کند. پس از تغییر [پیشرفت حساب](Content/Account-Progression.json)، فرمان دوم جدول سطح‌ها را بازسازی می‌کند.

```powershell
python -B -X utf8 Tools/check_fields.py --sync
python -B -X utf8 Tools/check_progression.py --csv Docs/Reports/Account-Progression.csv
```
