ROCCOPOS Tools
==============

العربي
------
هذا المجلد هو المكان الموحد لأدوات بناء وتجهيز The System.

الموجود حاليًا:
- RoccoposClientBuilder.exe
  يبني آخر نسخة من البرنامج، يضع إعدادات العميل والشعار، وينشئ The System Setup.exe واحدًا جاهزًا للإرسال، مع ملف معلومات نصي بجانبه.

المجلدات:
- configs: ملفات إعدادات محلية اختيارية. لا تضع كلمات مرور في Git.
- logos: شعارات العملاء.
- output: ملفات التثبيت النهائية وملفات المعلومات النصية فقط.
- logs: سجلات التشغيل المستقبلية.

قاعدة التنظيم:
- كل أداة لها ملف شرح باسمها بالعربي والإنجليزي.
- أدوات البناء لا تعدل كود التطبيق.
- كل عميل ينتج ملف تثبيت واحدًا وملف معلومات بجانبه داخل مجلد مستقل باسم العميل والتاريخ.
- ملفات ZIP ومجلدات البناء المؤقتة لا تُسلّم وتُحذف تلقائيًا.
- لا يتم تنفيذ عمليات Database تلقائيًا؛ الأداة تجهز إعدادات الاتصال فقط.

English
-------
This is the central folder for The System build and delivery tools.

Current tool:
- RoccoposClientBuilder.exe
  Builds the latest application, injects client settings and logo, and creates one The System Setup.exe installer plus an adjacent metadata text file.

Folders:
- configs: optional local configuration files. Never commit passwords.
- logos: client logos.
- output: final installers and their metadata text files only.
- logs: future execution logs.

Organization rules:
- Every tool has Arabic and English documentation.
- Build tools do not modify application source code.
- Each client installer is isolated by client name and timestamp.
- Temporary ZIP/publish/setup files are removed automatically and are not delivered.
- No database operation is executed automatically; the tool only prepares connection settings.
