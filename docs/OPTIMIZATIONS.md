# Параметры Windows

Все записи реестра относятся к HKCU. Журнал сохраняет исходный тип DWORD или String либо отсутствие значения. При неизвестном типе операция прекращается.

| Настройка | Запись | Что проверить |
|---|---|---|
| Game Mode | AutoGameModeEnabled = 1 | Настройки игрового режима |
| Game DVR | GameDVR_Enabled = 0 | Возможность записывать клипы |
| Захват приложений | AppCaptureEnabled = 0 | Захват Xbox |
| Фоновая запись | HistoricalCaptureEnabled = 0 | Запись последних моментов |
| Кнопка Xbox | UseNexusForGameBarEnabled = 0 | Вызов контроллером, Win+G остаётся |
| Прозрачность | EnableTransparency = 0 | Поверхности интерфейса |
| Анимация окон | MinAnimate = строка 0 | Сворачивание окон |
| Панель задач | TaskbarAnimations = 0 | Поддержка зависит от версии оболочки |
| Советы | SubscribedContent-338393Enabled = 0 | Предложения в параметрах |
| Ultimate Performance | Активная схема, при необходимости копия штатного шаблона | Температуры и потребление |
| Core Parking | Минимальная доля незапаркованных ядер AC = 100% | Запас охлаждения |

Состояние CPU Boost показано индексом текущей политики Windows. Оно не подтверждает включение Turbo Boost в BIOS. При совместной смене схемы и парковки исходный AC-индекс читается уже в новой схеме. При откате созданная NEXUS копия удаляется после возврата старой схемы.

## Планировщик и сеть

Win32PrioritySeparation влияет на политику распределения квантов и преимущество активного приложения. Интерпретация зависит от версии ОС и выбранных параметров производительности. Для i5-9400F с шестью потоками недостаточно оснований менять глобальную политику, приоритет процесса или привязку к ядрам. Сравнивайте время кадра, загрузку и нагрев. [Планирование потоков Windows](https://learn.microsoft.com/windows/win32/procthread/scheduling-priorities)

Изменения TCPNoDelay и TcpAckFrequency воздействуют на TCP. Для основного игрового UDP-трафика нет оснований менять эти параметры. SystemResponsiveness задаёт долю ресурсов для низкоприоритетных задач при работе MMCSS. Изменение глобальных лимитов без профилирования может ухудшить отзывчивость аудио. Доступны просмотр интерфейсов, DNS и 10 ICMP-запросов. [MMCSS](https://learn.microsoft.com/windows/win32/procthread/multimedia-class-scheduler-service)

## Руководства UEFI

- [ASUS PRIME Z390-A](https://dlcdnets.asus.com/pub/ASUS/mb/LGA1151/PRIME_Z390-A/E15017_PRIME_Z390-A_UM_V2_WEB.pdf)
- [MSI Z390-A PRO](https://download.msi.com/archive/mnu_exe/mb/E7B98v1.2.pdf)
- [GIGABYTE Z390 GAMING X](https://download.gigabyte.com/FileList/Manual/mb_manual_z390-gaming-x_v1_e.pdf)
- [ASRock Z390 Pro4](https://download.asrock.com/Manual/Z390%20Pro4.pdf)
