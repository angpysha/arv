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

Вивід для коректних входів 002 не змінюється, зокрема порожній `ToonWriter` дає `""`. Зміни поведінки
відносно 002 (усі — `ArgumentException`):

- ключ, що за §7.3 потребує лапок, зокрема з цифрою чи `.` на початку (002 писав такі без лапок);
  довільні ключі — через `ToonObject` і `ToonEncoder`, які беруть їх у лапки;
- повторний ключ верхнього рівня чи повторна назва поля в `Table` (002 дописував обидва рядки);
- рядок з непарним сурогатом (§3), під час `ToString()`.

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
public enum ToonPrimitiveKind { Null, Boolean, Integer, Double, String }
public sealed class ToonPrimitive : ToonValue
{
    public ToonPrimitiveKind Kind { get; }
    public bool BooleanValue { get; }   // інший Kind → InvalidOperationException
    public long Int64Value { get; }
    public double DoubleValue { get; }
    public string StringValue { get; }
}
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
public sealed record ToonOptions(int IndentSize = 2, char Delimiter = ',')   // ',', '\t', '|'
{
    public static ToonOptions Default { get; }
}   // недопустимі значення → ArgumentException з Encode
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
