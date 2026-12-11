// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Collections;

namespace ZeroInstall.Model.Design;

/// <summary>
/// A <see cref="TypeConverter"/> that delegates to an inner converter only available if <see cref="ModelFeatures.TypeConverters"/> is enabled.
/// </summary>
/// <param name="inner">The converter to delegate to; <c>null</c> for plain <see cref="TypeConverter"/> behavior.</param>
/// <remarks>This allows the trimmer to remove the inner converter and the reflection it uses.</remarks>
internal abstract class OptionalTypeConverter(TypeConverter? inner) : TypeConverter
{
    private readonly TypeConverter _inner = inner ?? new TypeConverter();

    /// <inheritdoc/>
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType)
        => _inner.CanConvertFrom(context, sourceType);

    /// <inheritdoc/>
    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType)
        => _inner.CanConvertTo(context, destinationType);

    /// <inheritdoc/>
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
        => _inner.ConvertFrom(context, culture, value);

    /// <inheritdoc/>
    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType)
        => _inner.ConvertTo(context, culture, value, destinationType);

    /// <inheritdoc/>
    public override bool GetCreateInstanceSupported(ITypeDescriptorContext? context)
        => _inner.GetCreateInstanceSupported(context);

    /// <inheritdoc/>
    public override object? CreateInstance(ITypeDescriptorContext? context, IDictionary propertyValues)
        => _inner.CreateInstance(context, propertyValues);

    /// <inheritdoc/>
    public override bool GetPropertiesSupported(ITypeDescriptorContext? context)
        => _inner.GetPropertiesSupported(context);

    /// <inheritdoc/>
    [RequiresUnreferencedCode("The Type of value cannot be statically discovered.")]
    public override PropertyDescriptorCollection? GetProperties(ITypeDescriptorContext? context, object value, Attribute[]? attributes)
        => _inner.GetProperties(context, value, attributes);
}
