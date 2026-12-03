# GuardCamera

<img src="assets/GuardCamera.png" alt="Иконка GuardCamera" width="80" height="80">

[![Скачать GuardCamera для Windows](https://img.shields.io/badge/Windows-%D0%A1%D0%BA%D0%B0%D1%87%D0%B0%D1%82%D1%8C%20GuardCamera-207a4f?style=for-the-badge)](https://github.com/dumuzeyn/GuardCamera/releases/latest/download/GuardCamera-Setup.msi)
[![English README](https://img.shields.io/badge/README-English-355d9b?style=for-the-badge)](#english)

GuardCamera — бесплатный любительский проект с открытым исходным кодом. Он даёт удобный интерфейс Windows для просмотра камер и регистраторов, которые уже доступны в вашем аккаунте мобильного приложения **Guarding Vision**. Связь с Guarding Vision ограничивается технической совместимостью. [Сайт Guarding Vision](https://www.guardingvision.com/) · [Страница мобильного приложения на русском](https://guardingvision.net/ru)

## Возможности

- Вход в существующий аккаунт, список регистраторов и поиск по камерам.
- Живой просмотр в раскладках на 1, 4, 9, 12 и 16 камер. Можно сохранить свой состав для каждого размера и добавить отдельные каналы с другого регистратора.
- Выбор HD или SD, полноэкранный режим, снимки и восстановление потока после некоторых сбоев.
- Общий код шифрования и отдельный код для каждого регистратора. Отдельный код можно задать правой кнопкой мыши по названию устройства.
- Запоминание учётных данных по выбору пользователя. Данные хранятся локально в зашифрованном виде. [Как хранится вход](docs/account-storage.md)
- Выбор времени архива по дневной шкале. Проверка состояния плеера и запуск отдельного канала локальной командой. [Локальное управление](docs/local-control.md)

## Установка

1. Скачайте MSI по кнопке вверху страницы и запустите установку. GuardCamera появится в меню «Пуск» и в списке установленных приложений Windows.
2. Откройте GuardCamera, выберите регион своего аккаунта и войдите. Используйте камеры, к которым у вас есть право доступа.
3. Для воспроизведения требуется совместимый видеокомпонент, установленный отдельно. Если приложение его не нашло, путь можно указать в «Настройках». Используйте компоненты только в пределах предоставленных вам прав.

Требуется Windows с .NET Framework 4.8. Совместимость зависит от модели регистратора, региона, настроек и версии стороннего компонента. Архив и звук поддерживаются экспериментально. Когда видеокомпонент воспроизводит архив, его кадры можно сохранить в MP4 без звука через FFmpeg. Установщик пока без цифровой подписи. [Релизы](https://github.com/dumuzeyn/GuardCamera/releases) · [Раскладки и архив](docs/multiview.md)

## Независимость проекта и лицензия

GuardCamera разрабатывается как некоммерческий любительский проект. Он выпущен независимо от Guarding Vision, Hikvision и связанных с ними организаций. Правообладатели не участвовали в разработке и не одобряли этот выпуск. Названия сторонних продуктов используются для обозначения совместимости и принадлежат их правообладателям.

Проект предоставляет только программу с интерфейсом для Windows. Облачный доступ, аккаунты, хранение видео и обслуживание оборудования остаются у соответствующих поставщиков. У GuardCamera нет собственного облака, платных услуг или серверов для приёма видео и паролей. Запросы аккаунта идут к используемому сервису, а локальные снимки сохраняются в папку, которую выбирает пользователь.

Оригинальные исходники и документация проекта доступны по открытой лицензии MIT. Лицензионный файл содержит разрешения на использование, изменение и распространение и условия об отсутствии гарантий. Лицензия проекта не предоставляет прав на сторонние товарные знаки, ПО, SDK, облачные сервисы или видеоматериалы. Установщик не включает мобильное приложение, прошивки или библиотеку видеодвижка Guarding Vision. [Лицензия MIT](LICENSE) · [Политика безопасности](SECURITY.md)

Совместимость использует недокументированный интерфейс и может измениться. При использовании стороннего сервиса и компонентов соблюдайте их условия и применимое законодательство, в том числе требования к доступу к камерам и обработке видео. [Условия Guarding Vision](https://www.guardingvision.com/views/terms/gv_termsofservice.html)

## Сборка

Приложение написано на C# и Windows Forms. Команда сборки и тестирования для Windows с .NET Framework 4.8

```powershell
.\build.ps1 -Test
```

Готовая программа появится в `dist\GuardCamera.exe`. Для сборки MSI дополнительно укажите `-WixPath wix` с WiX 5.0.2 или полный путь к `wix.exe` либо `wix.dll`.

---

## English

<img src="assets/GuardCamera.png" alt="GuardCamera app icon" width="80" height="80">

[![Download GuardCamera for Windows](https://img.shields.io/badge/Windows-Download_GuardCamera-207a4f?style=for-the-badge)](https://github.com/dumuzeyn/GuardCamera/releases/latest/download/GuardCamera-Setup.msi)
[![Русский README](https://img.shields.io/badge/README-Russian-355d9b?style=for-the-badge)](#guardcamera)

GuardCamera is a free, open-source hobby project. It provides a Windows interface for viewing cameras and recorders that are already accessible from your **Guarding Vision** mobile app account. Its connection to Guarding Vision is technical compatibility. [Guarding Vision website](https://www.guardingvision.com/) · [Mobile app information](https://guardingvision.net/)

### Features

- Sign in to an existing account, browse recorders, and search for cameras.
- View live video in 1-, 4-, 9-, 12-, or 16-camera layouts. Save a separate selection for each size and add individual channels from another recorder.
- Switch between HD and SD, view full-screen video, save snapshots, and recover playback after certain interruptions.
- Set a shared encryption code or a separate code for each recorder. Right-click a recorder's name to set its own code.
- Opt in to remembering credentials. Saved credentials are encrypted and stored locally. [Credential storage](docs/account-storage.md)
- Check playback status and start a selected channel with local PowerShell commands. [Local control](docs/local-control.md)

### Installation

1. Download the MSI using the button above and run it. GuardCamera will appear in the Windows Start menu and in the installed apps list.
2. Open GuardCamera, choose your account region, and sign in. Use cameras you are authorized to access.
3. Video playback requires a separately installed compatible video component. If it is not detected, select its location in Settings. Use components only under a license or other authorization that permits your use.

Requires Windows with .NET Framework 4.8. Compatibility depends on the recorder, region, settings, and third-party component version. Archive playback and audio support are experimental. When the video component plays an archive, FFmpeg can save its frames to MP4 without audio. The installer is currently unsigned. [Releases](https://github.com/dumuzeyn/GuardCamera/releases) · [Camera layouts and archives](docs/multiview.md)

### Independence and licensing

GuardCamera is a non-commercial hobby project developed independently of Guarding Vision, Hikvision, and their affiliates. The rights holders neither participated in its development nor endorsed this release. Third-party product names identify compatibility and belong to their respective owners.

This project provides a Windows desktop interface. The respective providers operate their cloud access, accounts, video storage, and equipment services. GuardCamera operates no cloud, paid service, or server that receives video or passwords. Account requests go to the relevant service, and snapshots are saved to a location the user chooses.

The project's original source code and documentation are available under the open-source MIT License. The license grants permission to use, modify, and distribute covered material and sets out its warranty disclaimer. It grants no rights to third-party trademarks, software, SDKs, cloud services, or video content. The installer contains no Guarding Vision mobile app, firmware, or video engine library. [MIT License](LICENSE) · [Security policy](SECURITY.md)

Compatibility relies on an undocumented interface and may change. When using third-party services or components, follow their terms and applicable laws, including requirements for authorized camera access and video processing. [Guarding Vision Terms of Service](https://www.guardingvision.com/views/terms/gv_termsofservice.html)

### Building

GuardCamera uses C# and Windows Forms. On Windows with .NET Framework 4.8, run the build and test script.

```powershell
.\build.ps1 -Test
```

The executable is written to `dist\GuardCamera.exe`. To build the MSI, also pass `-WixPath wix` with WiX 5.0.2 or specify the full path to `wix.exe` or `wix.dll`.
