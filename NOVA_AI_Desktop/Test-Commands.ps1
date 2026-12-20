$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition (Get-Content -Raw -Encoding UTF8 "$PSScriptRoot/CommandRouter.cs")
$tests = @(
    @('Нова, открой блокнот', 'open', 'notepad'),
    @('Пожалуйста, запусти калькулятор', 'open', 'calculator'),
    @('Открой папку загрузки', 'open', 'downloads'),
    @('Запусти Доту два', 'open', 'dota'),
    @('Сделай чуть потише', 'volume_down', '10'),
    @('Прибавь громкость на 20 процентов', 'volume_up', '20'),
    @('Поставь громкость на 35 процентов', 'volume_set', '35'),
    @('Включи звук', 'unmute', ''),
    @('Выключи звук', 'mute', ''),
    @('Перестань слушать', 'sleep', ''),
    @('Выключи микрофон', 'stop', ''),
    @('Какая сегодня дата?', 'date', ''),
    @('Закрой это окно', 'close', ''),
    @('Сделай скриншот', 'screenshot', ''),
    @('Не открывай блокнот', 'cancel', ''),
    @('Не нужно меня слушать', 'sleep', ''),
    @('Найди в интернете рецепт пирога', 'search', 'рецепт пирога'),
    @('Напиши Купить молоко', 'note', 'Купить молоко'),
    @('Удали все файлы', 'unknown', ''),
    @('Запусти командную строку', 'unknown', ''),
    @('Я просто говорю про калькулятор', 'unknown', '')
)
foreach ($t in $tests) {
    $result = [NOVA_AI_Desktop.CommandRouter]::Parse($t[0])
    if ($result.Name -ne $t[1] -or $result.Value -cne $t[2]) {
        throw "Failed: '$($t[0])' -> $($result.Name)/$($result.Value); expected $($t[1])/$($t[2])"
    }
}
$rest = ''
if (!([NOVA_AI_Desktop.CommandRouter]::Wake('Привет, Нова, открой браузер', [ref]$rest)) -or $rest -ne 'открой браузер') { throw 'Wake + command failed' }
if ([NOVA_AI_Desktop.CommandRouter]::Wake('вот новая песня', [ref]$rest)) { throw 'Unexpected wake' }
Write-Host "$($tests.Count) routing checks and 2 wake checks passed."
