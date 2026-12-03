using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace ParquetSharpRust.RowOriented;

internal static class TupleRowSchema
{
    internal const DynamicallyAccessedMemberTypes RowTypeMembers =
        DynamicallyAccessedMemberTypes.PublicConstructors |
        DynamicallyAccessedMemberTypes.NonPublicConstructors |
        DynamicallyAccessedMemberTypes.PublicFields |
        DynamicallyAccessedMemberTypes.NonPublicFields |
        DynamicallyAccessedMemberTypes.PublicProperties |
        DynamicallyAccessedMemberTypes.NonPublicProperties;

    internal static MemberInfo[] GetMembers([DynamicallyAccessedMembers(RowTypeMembers)] Type tupleType)
    {
        if (tupleType == null) throw new ArgumentNullException(nameof(tupleType));
        if (!tupleType.IsGenericType || !IsTuple(tupleType))
            return GetObjectMembers(tupleType);
        var definition = tupleType.GetGenericTypeDefinition();
        var arity = tupleType.GetGenericArguments().Length;
        var isValueTuple = definition == typeof(ValueTuple<>)
            || definition == typeof(ValueTuple<,>)
            || definition == typeof(ValueTuple<,,>)
            || definition == typeof(ValueTuple<,,,>)
            || definition == typeof(ValueTuple<,,,,>)
            || definition == typeof(ValueTuple<,,,,,>)
            || definition == typeof(ValueTuple<,,,,,,>);
        var isTuple = definition == typeof(Tuple<>)
            || definition == typeof(Tuple<,>)
            || definition == typeof(Tuple<,,>)
            || definition == typeof(Tuple<,,,>)
            || definition == typeof(Tuple<,,,,>)
            || definition == typeof(Tuple<,,,,,>)
            || definition == typeof(Tuple<,,,,,,>);
        if (!isValueTuple && !isTuple)
            throw new NotSupportedException($"Row type {tupleType} is not a supported tuple. Supported tuple arities are 1 through 7.");

        var members = new MemberInfo[arity];
        for (var index = 0; index < arity; ++index)
        {
            var name = $"Item{index + 1}";
            members[index] = isValueTuple
                ? tupleType.GetField(name) ?? throw new NotSupportedException($"Tuple field {name} is unavailable.")
                : tupleType.GetProperty(name) ?? throw new NotSupportedException($"Tuple property {name} is unavailable.");
        }
        return members;
    }

    private static bool IsTuple(Type type) =>
        type.IsGenericType && type.Namespace == "System" &&
        (type.Name.StartsWith("Tuple`", StringComparison.Ordinal) ||
         type.Name.StartsWith("ValueTuple`", StringComparison.Ordinal));

    private static MemberInfo[] GetObjectMembers([DynamicallyAccessedMembers(RowTypeMembers)] Type type)
    {
        if ((!type.IsClass && !type.IsValueType) || type.IsAbstract || type.ContainsGenericParameters ||
            type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) ||
            type == typeof(Half) ||
            type == typeof(ValueTuple) || type.IsArray || Nullable.GetUnderlyingType(type) != null)
            throw new NotSupportedException($"Row type {type} is not a supported class, struct, or tuple (arity 1 through 7).");

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var members = type.GetFields(flags).Cast<MemberInfo>().Concat(type.GetProperties(flags))
            .Where(member => member.GetCustomAttribute<MapToColumnAttribute>() != null ||
                member is FieldInfo { IsPublic: true } ||
                member is PropertyInfo { GetMethod.IsPublic: true })
            .OrderBy(member => member.MetadataToken)
            .ThenBy(member => member.DeclaringType!.FullName, StringComparer.Ordinal).ToArray();
        if (members.Length == 0)
            throw new NotSupportedException($"Row type {type} has no fields or properties to map.");
        if (members.Select(member => member.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != members.Length)
            throw new NotSupportedException($"Row type {type} has ambiguous member names.");
        foreach (var member in members)
        {
            if (member is PropertyInfo property &&
                (property.GetIndexParameters().Length != 0 || property.GetMethod == null))
                throw new NotSupportedException($"Row property {member.Name} must have a getter and must not be an indexer.");
            ValidateScalar(GetMemberType(member));
        }
        return members;
    }

    internal static void ValidateScalar(Type type)
    {
        var scalar = Nullable.GetUnderlyingType(type) ?? type;
        if (scalar != typeof(bool) && scalar != typeof(sbyte) && scalar != typeof(byte) &&
            scalar != typeof(short) && scalar != typeof(ushort) && scalar != typeof(int) &&
            scalar != typeof(uint) && scalar != typeof(long) && scalar != typeof(ulong) &&
            scalar != typeof(float) && scalar != typeof(double) && scalar != typeof(Half) &&
            scalar != typeof(decimal) &&
            scalar != typeof(string) && scalar != typeof(byte[]) && scalar != typeof(Guid) &&
            scalar != typeof(Date) && scalar != typeof(DateTime) && scalar != typeof(DateOnly) &&
            scalar != typeof(TimeSpan) && scalar != typeof(TimeOnly))
            throw new NotSupportedException($"Row member type {type} is not a supported flat scalar logical type.");
    }

    internal static Type GetMemberType(MemberInfo member) => member switch
    {
        FieldInfo field => field.FieldType,
        PropertyInfo property => property.PropertyType,
        _ => throw new NotSupportedException($"Row member {member.Name} is not supported.")
    };

    internal static Column[] CreateColumns([DynamicallyAccessedMembers(RowTypeMembers)] Type tupleType, string[]? columnNames)
    {
        var members = GetMembers(tupleType);
        if (columnNames != null && columnNames.Length != members.Length)
            throw new ArgumentException($"Row type {tupleType} has {members.Length} members, but {columnNames.Length} column names were provided.", nameof(columnNames));

        var columns = new Column[members.Length];
        for (var index = 0; index < members.Length; ++index)
        {
            var member = members[index];
            var type = GetMemberType(member);
            ValidateScalar(type);
            var scale = member.GetCustomAttribute<ParquetDecimalScaleAttribute>();
            var mapping = member.GetCustomAttribute<MapToColumnAttribute>();
            if (columnNames == null && mapping != null && string.IsNullOrEmpty(mapping.ColumnName))
                throw new ArgumentException($"Row member {member.Name} has an empty column mapping.");
            var isDecimal = (Nullable.GetUnderlyingType(type) ?? type) == typeof(decimal);
            if (isDecimal && scale == null)
                throw new ArgumentException($"Decimal member {member.Name} requires {nameof(ParquetDecimalScaleAttribute)} or explicit Column definitions.");
            if (!isDecimal && scale != null)
                throw new ArgumentException($"Non-decimal member {member.Name} has {nameof(ParquetDecimalScaleAttribute)}.");
            columns[index] = new Column(type,
                columnNames == null
                    ? mapping?.ColumnName ?? member.Name
                    : columnNames[index],
                isDecimal ? LogicalType.Decimal(29, scale!.Scale) : null);
        }
        return columns;
    }

    internal static int[] GetReadColumnIndices(MemberInfo[] members, SchemaDescriptor schema)
    {
        var mappings = members.Select(member => member.GetCustomAttribute<MapToColumnAttribute>()).ToArray();
        if (mappings.All(mapping => mapping == null))
        {
            if (schema.NumColumns != members.Length)
                throw new NotSupportedException($"Row has {members.Length} members, but the file has {schema.NumColumns} columns.");
            return Enumerable.Range(0, members.Length).ToArray();
        }
        if (mappings.Any(mapping => mapping == null))
            throw new ArgumentException("When using MapToColumnAttribute for reading, all members must have a mapping.");
        if (mappings.Any(mapping => string.IsNullOrEmpty(mapping!.ColumnName)))
            throw new ArgumentException("Row column mappings must not be empty.");
        if (mappings.Select(mapping => mapping!.ColumnName).Distinct(StringComparer.Ordinal).Count() != members.Length)
            throw new ArgumentException("Each row member must map to a unique column.");
        return mappings.Select(mapping =>
        {
            var matches = Enumerable.Range(0, schema.NumColumns)
                .Where(index => schema.Column(index).Name == mapping!.ColumnName).ToArray();
            if (matches.Length != 1)
                throw new ArgumentException($"Mapped column '{mapping!.ColumnName}' must exist exactly once in the file.");
            return matches[0];
        }).ToArray();
    }

    internal static Expression CreateRow([DynamicallyAccessedMembers(RowTypeMembers)] Type type, MemberInfo[] members, Expression[] values)
    {
        bool CanInitialize(MemberInfo member) => member switch
        {
            FieldInfo field => field.IsPublic && !field.IsInitOnly,
            PropertyInfo property => property.SetMethod?.IsPublic == true,
            _ => false
        };
        var canInitialize = (type.IsValueType || type.GetConstructor(Type.EmptyTypes) != null) &&
            members.All(CanInitialize);
        var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .Where(ctor => ctor.GetParameters().Length == members.Length).ToArray();
        if (constructors.Length == 0 && !canInitialize)
            constructors = type.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(ctor => ctor.GetParameters().Length == members.Length).ToArray();
        var matches = constructors.Select(ctor => new
        {
            Constructor = ctor,
            Indices = ctor.GetParameters().Select(parameter => Array.FindIndex(members, member =>
                string.Equals(member.Name, parameter.Name, StringComparison.OrdinalIgnoreCase) &&
                GetMemberType(member) == parameter.ParameterType)).ToArray()
        }).Where(match => match.Indices.All(index => index >= 0) &&
            match.Indices.Distinct().Count() == members.Length).ToArray();
        if (matches.Length > 1)
            throw new NotSupportedException($"Row type {type} has ambiguous constructors.");
        if (matches.Length == 1)
            return Expression.New(matches[0].Constructor, matches[0].Indices.Select(index => values[index]));
        if (canInitialize)
            return Expression.MemberInit(Expression.New(type),
                members.Select((member, index) => Expression.Bind(member, values[index])));
        throw new NotSupportedException($"Row type {type} requires writable public members and a default constructor, or an unambiguous constructor with matching member names and types.");
    }

    internal static void ValidateColumns(MemberInfo[] tupleMembers, SchemaDescriptor schema)
    {
        if (schema.NumColumns != tupleMembers.Length)
            throw new ArgumentException($"Row type has {tupleMembers.Length} members, but the schema has {schema.NumColumns} columns.", nameof(schema));

        for (var index = 0; index < tupleMembers.Length; ++index)
        {
            var memberType = GetMemberType(tupleMembers[index]);
            ValidateScalar(memberType);
            var descriptor = schema.Column(index);
            var expectedType = descriptor.Type;
            if (descriptor.Nullable && expectedType.IsValueType)
                expectedType = ColumnDescriptor.GetNullableValueType(expectedType);
            var isValidDateMember = descriptor.Logical == 7 && (descriptor.Nullable
                ? memberType == typeof(Date?) || memberType == typeof(DateOnly?) || memberType == typeof(DateTime?)
                : memberType == typeof(Date) || memberType == typeof(DateOnly) || memberType == typeof(DateTime));
            if (memberType != expectedType && !isValidDateMember)
                throw new InvalidCastException($"Row member {tupleMembers[index].Name} has type {memberType}, but column {index} requires {expectedType}.");
        }
    }

    internal static void ValidateLogicalTypeFactory(LogicalTypeFactory logicalTypeFactory)
    {
        if (logicalTypeFactory == null) throw new ArgumentNullException(nameof(logicalTypeFactory));
        if (logicalTypeFactory.DateAsDateOnly || logicalTypeFactory.TimeAsTimeOnly)
            throw new NotSupportedException("Custom date and time mappings are not supported by row APIs.");

        var defaultFactory = new LogicalTypeFactory();
        var supportedTypes = new[]
        {
            typeof(bool), typeof(sbyte), typeof(byte), typeof(short), typeof(ushort),
            typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float),
            typeof(double), typeof(string), typeof(byte[]), typeof(Guid), typeof(Date), typeof(DateTime),
            typeof(TimeSpan), typeof(DateOnly), typeof(TimeOnly)
        };
        foreach (var type in supportedTypes)
        {
            var hasExpected = defaultFactory.TryGetParquetTypes(type, out var expected);
            var hasActual = logicalTypeFactory.TryGetParquetTypes(type, out var actual);
            if (hasExpected != hasActual ||
                hasExpected && (!expected.Item1.Equals(actual.Item1)
                    || expected.Item2 != actual.Item2
                    || expected.Item3 != actual.Item3))
                throw new NotSupportedException($"Custom logical type mapping for {type} is not supported by row APIs.");
        }
    }
}
