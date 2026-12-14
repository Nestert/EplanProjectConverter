# Сборка и тестирование

## Среда

Windows x64, Windows PowerShell 5.1 и установленная целевая платформа EPLAN Electric P8 с её API DLL. Для сборки одной версии вторая установка не нужна. Используются классические проекты C# 5 и MSBuild. Для 2023 установите targeting pack .NET Framework 4.7.2, для 2026 — 4.8.1. При отсутствии пакета скрипт использует резервный компилятор Framework64. Он проверяет исходники и совместимость с местными API DLL без проверки по целевым reference assemblies.

`EplanProjectConverter.sln` включает Core, add-in и консольные тесты. Файлы общих компонентов подключены в проектах через `Compile Include`. Все необходимые исходники есть в этом репозитории.

## Сборка пакета

Запустите из корня репозитория. Для автономной сборки используйте 2023.

```powershell
$v = '2023'
foreach ($step in 'build-project-converter','stage-project-converter','create-project-converter-distribution') {
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\$step.ps1" -EplanVersion $v -Configuration Release
    if ($LASTEXITCODE) { throw "$step failed for EPLAN $v" }
}
```

1. `build-project-converter.ps1` ищет полную установку заданного семейства, компилирует три проекта и запускает тесты. При необходимости укажите для этого шага `-EplanApiBin 'D:\EPLAN\Platform\2026.0.3\Bin'`. Результат находится в `artifacts\project-converter\<год>\Release\build`.
2. `stage-project-converter.ps1` проверяет семейство и версии DLL, подставляет параметры в шаблоны установки и создаёт `SHA256SUMS.txt`. В Release нет PDB и библиотек EPLAN.
3. `create-project-converter-distribution.ps1` проверяет пакет, создаёт ZIP и отдельный файл SHA-256 в `artifacts\distribution`.

Для отладки замените `Release` на `Debug` на всех шагах. Для запуска только сборки и тестов достаточно первого шага. Параметр `-EplanRuntimeSigned` добавляет атрибут сборки и не заменяет подпись EPLAN. В опубликованных ZIP этот параметр не используется.

## Регистрация

Для обычной установки используйте `INSTALL.cmd` из распакованного ZIP. При нестандартном пути перейдите в папку с `INSTALL.cmd` и проверьте параметры следующей командой.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\TOOLS\register-project-converter-debug.ps1 -Package -EplanVersion 2026 -Operation register -EplanApiBin 'D:\EPLAN\Platform\2026.0.3\Bin' -WhatIf
```

После проверки закройте EPLAN и повторите без `-WhatIf`. Для удаления используйте `-Operation unregister` с тем же путём. Режим `-Package` работает с DLL из BIN распакованного пакета и для Release, и для Debug.

Для централизованной регистрации через `CFG\install.xml` есть скрипт `scripts\install-project-converter-addon.ps1` с параметрами `-Configuration Release -EplanVersion 2026 -Operation register`. Для удаления используйте тот же скрипт с `-Operation unregister`. Выберите только один способ регистрации.

Для работы с другими платформами вне автономного режима плагин ищет другие версии платформы в стандартной папке EPLAN\Platform и рядом с текущей установкой. Если целевая версия находится в другом месте, запустите обработку архива прямо в нужной версии EPLAN.

## Проверка установленного пакета в EPLAN 2023

После перезапуска выполните [диагностику регистрации](../scripts/inspect-project-converter-registration.cs) через [Scripts → Run](https://www.eplan.help/en-us/Infoportal/Content/api/2023/Scripts.html). В журнале `%LocalAppData%\Company\EplanProjectConverter\logs\registration-*.txt` сверяйте номер процесса в имени, время UTC и версию платформы. Сценарий читает состояние текущего сеанса. Он не загружает модуль самостоятельно и не открывает проект.

Для пакета Preview 7 в 2023.0.3.19351 проверены регистрация из каталога ZIP через `TOOLS\register-project-converter-debug.ps1 -Package`, автозагрузка двух DLL с совпадением SHA-256, единственная кнопка после перезапуска и одно окно после повторного вызова команды. Из формы проведён автономный импорт обычного архива 2026.0.3.25794 с контрольным восстановлением в 2023. На компьютере физически установлены обе версии.

В одном профиле со старыми настройками другого модуля [EplApiModuleAction](https://www.eplan.help/en-US/infoportal/content/api/2023/EplApiModuleAction.html) при снятии регистрации выдал ошибку об отсутствующем значении `ModuleName`. В следующем процессе конвертер загрузился повторно. Код возврата скрипта не подтверждает снятие регистрации. При таком результате сохраните папку пакета, текст ошибки и отчёт диагностики. Не устанавливайте вторую копию поверх действующей и не очищайте настройки посторонних модулей.

## Проверка перед распространением

Из Windows PowerShell x64 после Release для 2023 запустите проверку формы с обычной копией 2026.0.3.25794. Тест проверяет выбор режима без конвертации.

```powershell
powershell.exe -NoProfile -Sta -ExecutionPolicy Bypass -File .\scripts\test-project-converter-offline.ps1 -Configuration Release -Archive 'D:\Test\Example.zw1'
```

- Проверьте обе Release-сборки и консольные тесты. Сравните содержимое ZIP с подготовленным пакетом и его манифестом. Проверьте установочные скрипты с `-WhatIf`.
- Для проверки в приложении используйте копию тестового проекта. После установки перезапустите EPLAN. Проверьте, что в группе «Инструменты проекта» одна кнопка и доступны обе команды `CompanyProjectConverterOpen` и `CompanyProjectConverterWorker`.
- Проверьте обычное обновление, подготовку из открытого проекта и из архива, перенос одного .zw1 на ПК с более ранней версией EPLAN и прямой запуск из 2023 на обычной резервной копии 2026. Проверьте обе ветки с локальной 2026 и с помощником, недоступную папку, отказ при повреждённом ответе и сохранение папки при диагностике. Сверьте контрольные суммы документов и изображений, откройте отчёт, проверьте историю и отмену.
- Не публикуйте библиотеки EPLAN, отладочные символы, проекты, папки рабочих копий и логи. Обновляйте одновременно версии в AssemblyInfo, шаблонах пакета, скриптах сборки и ссылках README.
