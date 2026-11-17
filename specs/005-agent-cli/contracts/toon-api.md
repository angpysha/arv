# Contract: TOON API `Arv.Cli.Output` (005, для 006 і наступних спек)

Сигнатури орієнтовні щодо імен параметрів; склад типів і поведінка обов'язкові.

## Сумісне API 002 (не змінюється)

```csharp
public readonly struct ToonCell { FromString(string); FromInt64(long); implicit from string/long; }
public sealed class ToonWriter
{
    public ToonWriter Field(string key, string value);
    public ToonWriter Field(string key, long value);
    public ToonWriter Field(string key, bool value);
    public ToonWriter Table(string name, IReadOnlyList<string> fields, IReadOnlyList<IReadOnlyList<ToonCell>> rows);
    public ToonWriter Field(string key, ToonValue value);   // (005) нове
    public override string ToString();                       // документ + один "\n"
}
```

Вивід для коректних входів 002 не змінюється. Ключі `ToonWriter` — лише `^[A-Za-z_][A-Za-z0-9_.]*$`,
інакше `ArgumentException` (research R-TOON-5); довільні ключі — через `ToonObject` і `ToonEncoder`.

## Нове API (`Arv.Cli.Output.Toon`)

```csharp
public abstract class ToonValue
{
    public static ToonValue Null { get; }
    public static ToonValue From(bool value);
    public static ToonValue From(long value);
    public static ToonValue From(double value);      // NaN/±∞ → null, -0 → 0
    public static ToonValue From(string value);      // null → ArgumentNullException
}
public sealed class ToonPrimitive : ToonValue { /* kind + value */ }
public sealed class ToonObject : ToonValue
{
    public ToonObject Add(string key, ToonValue value);   // порядок вставки; дублікат → ArgumentException
    public IReadOnlyList<KeyValuePair<string, ToonValue>> Fields { get; }
}
public sealed class ToonArray : ToonValue
{
    public ToonArray Add(ToonValue item);
    public IReadOnlyList<ToonValue> Items { get; }
}
public sealed record ToonOptions(int IndentSize = 2, char Delimiter = ',');   // ',', '\t', '|'
public static class ToonEncoder
{
    public static string Encode(ToonValue root, ToonOptions? options = null);   // без кінцевого "\n"
}
```

- Форма обирається за даними (research R-TOON-2): поле-об'єкт, keyed tabular, inline, tabular з
  вкладеними групами, list form.
- Помилки кодування (`ArgumentException`): непарний сурогат у рядку чи ключі, дублікат ключа,
  непідтримуваний роздільник, `IndentSize < 1`.
- Для stdout команди використовують `ToonWriter.ToString()` або `ToonEncoder.Encode(...) + "\n"`.
