using Oracle.ManagedDataAccess.Client;
using Qsm.QTools.Oracle.Dynamic;
using Qsm.QTools.Oracle.Extension;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Dynamic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using static Qsm.QTools.Oracle.Mapper.QDataTable;
using static Qsm.QTools.Oracle.Mapper.QMapper;


namespace Qsm.QTools.Oracle.Mapper
{

    public enum CommandFlags
    {
        /// <summary>
        /// No additional flags
        /// </summary>
        None = 0,
        /// <summary>
        /// Should data be buffered before returning?
        /// </summary>
        Buffered = 1,
        /// <summary>
        /// Can async queries be pipelined?
        /// </summary>
        Pipelined = 2,
        /// <summary>
        /// Should the plan cache be bypassed?
        /// </summary>
        NoCache = 4,
    }

    [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
    internal sealed class NotNullWhenAttribute : Attribute
    {
        public NotNullWhenAttribute(bool returnValue) => ReturnValue = returnValue;

        public bool ReturnValue { get; }
    }
    public  struct ColInfo
    {
        public string[] Columns;
        public int[] Ordinals;
        public ColInfo(string[] cols, int[] ord)
        {
            Columns = cols;
            Ordinals = ord;
        }
    }
    internal  static class QMapper
    {
        public class Identity : IEquatable<Identity>
        {
            internal virtual int TypeCount => 0;

            internal virtual Type GetType(int index) => throw new IndexOutOfRangeException(nameof(index));
            public Identity ForDynamicParameters(Type type) =>
                new Identity(sql, commandType, dbName, this.type, type, 0);
            public Identity(string sql, CommandType? commandType, IDbConnection connection, Type? type)
                          : this(sql, commandType, connection.Database, type, null, 0) { }

            internal Identity(string sql, CommandType? commandType, IDbConnection connection, Type? type, Type? parametersType)
                : this(sql, commandType, connection.Database, type, parametersType, 0) { }

            private protected Identity(string sql, CommandType? commandType, string? dbname, Type? type, Type? parametersType, int otherTypesHash)
            {
                this.sql = sql;
                this.commandType = commandType;
                this.dbName = dbname;
                this.type = type;
                this.parametersType = parametersType;

                unchecked
                {
                    hashCode = 17; // we *know* we are using this in a dictionary, so pre-compute this
                    hashCode = (hashCode * 23) + commandType.GetHashCode();
                    hashCode = (hashCode * 23) + (sql?.GetHashCode() ?? 0);
                    hashCode = (hashCode * 23) + (type?.GetHashCode() ?? 0);
                    hashCode = (hashCode * 23) + otherTypesHash;
                    hashCode = (hashCode * 23) + dbName.GetHashCode();
                    hashCode = (hashCode * 23) + (parametersType?.GetHashCode() ?? 0);
                }
            }

            public override bool Equals(object? obj) => Equals(obj as Identity);


            public readonly string sql;

            public string Sql => sql;
            public readonly CommandType? commandType;

            public CommandType? CommandType => commandType;

            public readonly int hashCode;

            public readonly Type? type;

            public Type? Type => type;

            public readonly string dbName;


            public readonly Type? parametersType;

            public Type? ParametersType => parametersType;

            public override int GetHashCode() => hashCode;

            public override string ToString() => sql;

            public bool Equals(Identity? other)
            {
                if (ReferenceEquals(this, other)) return true;
                if (other is null) return false;

                int typeCount;
                return
                  type == other.type
                   && sql == other.sql
                   && commandType == other.commandType
                   && dbName == (other.dbName)
                   && parametersType == other.parametersType
                   && (typeCount = TypeCount) == other.TypeCount
                   && (typeCount == 0 || TypesEqual(this, other, typeCount));
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static bool TypesEqual(Identity x, Identity y, int count)
            {
                if (y.TypeCount != count) return false;
                for (int i = 0; i < count; i++)
                {
                    if (x.GetType(i) != y.GetType(i))
                        return false;
                }
                return true;
            }
        }

        public  readonly struct TypeDeserializer
        {
            public readonly int Hash;
            public readonly Func<DbDataReader, object> Func;

            public TypeDeserializer(int hash, Func<DbDataReader, object> func)
            {
                Hash = hash;
                Func = func;
            }



        }

       
        public  struct QTypeDeserializer
        {
            public readonly int Hash;
            public readonly Func<DbDataReader, ColInfo, dynamic> Func;
            public readonly Func<DbDataReader, ColInfo, object> Func2;
            public readonly Func<DbDataReader, object> Func3;
            public ColInfo? Columns;
            public List<ColInfo> ColumnsInfo = new List<ColInfo>();
            public readonly List<Func<DbDataReader, dynamic>> lstFunc;

            public QTypeDeserializer(int hash, Func<DbDataReader, ColInfo, dynamic> func)
            {
                Hash = hash;
                Func = func;
                //Columns=col 

            }
            public QTypeDeserializer(int hash, Func<DbDataReader, dynamic> func)
            {
                Hash = hash;
                Func3 = func;

                //Columns=col 

            }
            public QTypeDeserializer(int hash, Func<DbDataReader, ColInfo, object>? func, ColInfo cols)
            {
                Hash = hash;
                Func2 = func;
                Columns = cols;
            }
        }
        public  class CacheInfo
        {
            public CacheInfo()
            {

            }
            public CacheInfo(int cnt)
            {
                inf = new List<ColInfo>(cnt);
            }
            public QDeserializer TDeserializer { get; set; }
            public TypeDeserializer Deserializer { get; set; }
            public QTypeDeserializer QDeserializer { get; set; }
            public List<ColInfo>? inf = new List<ColInfo>();
            public ColInfo? colInfo { get; set; }
            public Func<DbDataReader, object>[]? OtherDeserializers { get; set; }
            public Action<IDbCommand, object?>? ParamReader { get; set; }
            private int hitCount;
            public int GetHitCount() { return Interlocked.CompareExchange(ref hitCount, 0, 0); }
            public void RecordHit() { Interlocked.Increment(ref hitCount); }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Identity, CacheInfo> _queryCache = new();

        public static class Settings
        {
            private const CommandBehavior DefaultAllowedCommandBehaviors = ~(CommandBehavior.SingleResult | CommandBehavior.SingleRow);
            internal static CommandBehavior AllowedCommandBehaviors { get; private set; } = DefaultAllowedCommandBehaviors;

            private static void SetAllowedCommandBehaviors(CommandBehavior behavior, bool enabled)
            {
                if (enabled) AllowedCommandBehaviors |= behavior;
                else AllowedCommandBehaviors &= ~behavior;
            }
            public static bool UseSingleResultOptimization
            {
                get { return (AllowedCommandBehaviors & CommandBehavior.SingleResult) != 0; }
                set { SetAllowedCommandBehaviors(CommandBehavior.SingleResult, value); }
            }
            /// <summary>
            /// Gets or sets whether Dapper should use the CommandBehavior.SingleRow optimization
            /// </summary>
            /// <remarks>Note that on some DB providers this optimization can have adverse performance impact</remarks>
            public static bool UseSingleRowOptimization
            {
                get { return (AllowedCommandBehaviors & CommandBehavior.SingleRow) != 0; }
                set { SetAllowedCommandBehaviors(CommandBehavior.SingleRow, value); }
            }

            internal static bool DisableCommandBehaviorOptimizations(CommandBehavior behavior, Exception ex)
            {
                if (AllowedCommandBehaviors == DefaultAllowedCommandBehaviors
                    && (behavior & (CommandBehavior.SingleResult | CommandBehavior.SingleRow)) != 0)
                {
                    if (ex.Message.Contains(nameof(CommandBehavior.SingleResult))
                        || ex.Message.Contains(nameof(CommandBehavior.SingleRow)))
                    { // some providers just allow these, so: try again without them and stop issuing them
                        SetAllowedCommandBehaviors(CommandBehavior.SingleResult | CommandBehavior.SingleRow, false);
                        return true;
                    }
                }
                return false;
            }

            static Settings()
            {
                SetDefaults();
            }

        
            public static void SetDefaults()
            {
                CommandTimeout = null;
                ApplyNullValues = PadListExpansions = UseIncrementalPseudoPositionalParameterNames = false;
                AllowedCommandBehaviors = DefaultAllowedCommandBehaviors;
                FetchSize = InListStringSplitCount = -1;
            }

            
            public static int? CommandTimeout { get; set; }
             
            public static bool ApplyNullValues { get; set; }

           
            public static bool PadListExpansions { get; set; }
        
            public static int InListStringSplitCount { get; set; } = -1;

            public static bool UseIncrementalPseudoPositionalParameterNames { get; set; }
            public static long FetchSize
            {
                get => Volatile.Read(ref s_FetchSize);
                set
                {
                    if (Volatile.Read(ref s_FetchSize) != value)
                    {
                        Volatile.Write(ref s_FetchSize, value);
                        //QSqlCommand.ResetCommandInitCache(); // if this setting is useful: we've invalidated things
                    }
                }
            }
            public static bool SupportLegacyParameterTokens { get; set; } = true;

            private static long s_FetchSize = 100;
        }

        internal static partial class CompiledRegex
        {

            private const string
                WhitespaceOrReservedPattern = @"[\s;/\-+*]|^vacuum$|^commit$|^rollback$|^revert$",
                LegacyParameterPattern = @"(?<![\p{L}\p{N}@_])[?@:](?![\p{L}\p{N}@_])", // look for ? / @ / : *by itself* - see SupportLegacyParameterTokens
                LiteralTokensPattern = @"(?<![\p{L}\p{N}_])\{=([\p{L}\p{N}_]+)\}", // look for {=abc} to inject member abc as a literal
                PseudoPositionalPattern = @"\?([\p{L}_][\p{L}\p{N}_]*)\?"; // look for ?abc? for the purpose of subst back to ? using member abc



            internal static Regex LegacyParameter { get; }
                = new(LegacyParameterPattern, RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled);
            internal static Regex LiteralTokens { get; }
                = new(LiteralTokensPattern, RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled);
            internal static Regex PseudoPositional { get; }
            = new(PseudoPositionalPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
            internal static Regex WhitespaceOrReserved { get; }
                = new(WhitespaceOrReservedPattern, RegexOptions.Compiled | RegexOptions.IgnoreCase);

        }
        private static DbDataReader ExecuteReaderWithFlagsFallback(IDbCommand cmd, bool wasClosed, CommandBehavior behavior)
        {
            try
            {
                return GetDbDataReader(cmd.ExecuteReader(GetBehavior(wasClosed, behavior)));
            }
            catch (ArgumentException ex)
            { // thanks, Sqlite!
                if (Settings.DisableCommandBehaviorOptimizations(behavior, ex))
                {
                    // we can retry; this time it will have different flags
                    return GetDbDataReader(cmd.ExecuteReader(GetBehavior(wasClosed, behavior)));
                }
                throw;
            }
        }
        private static CommandBehavior GetBehavior(bool close, CommandBehavior @default)
        {
            return (close ? (@default | CommandBehavior.CloseConnection) : @default) & Settings.AllowedCommandBehaviors;
            // return X;
        }
        static DbDataReader GetDbDataReader(IDataReader reader)
        {
            return reader as DbDataReader;
        }
        private static void SetQueryCache(Identity key, CacheInfo value)
        {
            if (Interlocked.Increment(ref collect) == COLLECT_PER_ITEMS)
            {
                CollectCacheGarbage();
            }
            _queryCache[key] = value;
        }
        private const int COLLECT_PER_ITEMS = 1000, COLLECT_HIT_COUNT_MIN = 0;
        private static int collect;
        private static void CollectCacheGarbage()
        {
            try
            {
                foreach (var pair in _queryCache)
                {
                    if (pair.Value.GetHitCount() <= COLLECT_HIT_COUNT_MIN)
                    {
                        _queryCache.TryRemove(pair.Key, out var _);
                    }
                }
            }

            finally
            {
                Interlocked.Exchange(ref collect, 0);
            }
        }

        private static bool TryGetQueryCache(Identity key, [NotNullWhen(true)] out CacheInfo? value)
        {
            if (_queryCache.TryGetValue(key, out value!))
            {
                value.RecordHit();
                return true;
            }
            value = null;
            return false;
        }


        private static CacheInfo GetCacheInfo(Identity identity, bool addToCache, int? cnt = 1)
        {
            if (!TryGetQueryCache(identity, out CacheInfo? info))
            {

                info = new CacheInfo(cnt ?? 1);



                if (addToCache) SetQueryCache(identity, info);
            }
            return info;
        }
        private static bool ShouldPassByPosition(string sql)
        {
            return sql?.IndexOf('?') >= 0 && CompiledRegex.PseudoPositional.IsMatch(sql);
        }

        private static void PassByPosition(IDbCommand cmd)
        {
            if (cmd.Parameters.Count == 0) return;

            Dictionary<string, IDbDataParameter> parameters = new(StringComparer.Ordinal);

            foreach (IDbDataParameter param in cmd.Parameters)
            {
                if (!string.IsNullOrEmpty(param.ParameterName)) parameters[param.ParameterName] = param;
            }
            var consumed = new HashSet<string>(StringComparer.Ordinal);
            bool firstMatch = true;
            int index = 0; // use this to spoof names; in most pseudo-positional cases, the name is ignored, however:
                           // for "snowflake", the name needs to be incremental i.e. "1", "2", "3"
            cmd.CommandText = CompiledRegex.PseudoPositional.Replace(cmd.CommandText, match =>
            {
                string key = match.Groups[1].Value;
                if (!consumed.Add(key))
                {
                    throw new InvalidOperationException("When passing parameters by position, each parameter can only be referenced once");
                }
                else if (parameters.TryGetValue(key, out IDbDataParameter? param))
                {
                    if (firstMatch)
                    {
                        firstMatch = false;
                        cmd.Parameters.Clear(); // only clear if we are pretty positive that we've found this pattern successfully
                    }
                    // if found, return the anonymous token "?"
                    if (Settings.UseIncrementalPseudoPositionalParameterNames)
                    {
                        param.ParameterName = (++index).ToString();
                    }
                    cmd.Parameters.Add(param);
                    parameters.Remove(key);
                    consumed.Add(key);
                    return "?";
                }
                else
                {
                    // otherwise, leave alone for simple debugging
                    return match.Value;
                }
            });
        }

     
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static T GetValue<T>(DbDataReader reader, Type effectiveType, object? val)
        {
            if (val is T tVal)
            {
                return tVal;
            }
            else if (val is null && (!effectiveType.IsValueType || Nullable.GetUnderlyingType(effectiveType) is not null))
            {
                return default!;
            }
            else if (val is Array array && typeof(T).IsArray)
            {
                var elementType = typeof(T).GetElementType()!;
                var result = Array.CreateInstance(elementType, array.Length);
                for (int i = 0; i < array.Length; i++)
                    result.SetValue(Convert.ChangeType(array.GetValue(i), elementType, CultureInfo.InvariantCulture), i);
                return (T)(object)result;
            }
            else
            {
                try
                {
                    var convertToType = Nullable.GetUnderlyingType(effectiveType) ?? effectiveType;
                    return (T)Convert.ChangeType(val, convertToType, CultureInfo.InvariantCulture)!;
                }
                catch (Exception ex)
                {
                    return default!; // For the compiler - we've already thrown
                }
            }
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("ApiDesign", "RS0026:Do not add multiple public overloads with optional parameters", Justification = "Grandfathered")]
         
        private static ICollection<T> _ExecQueryW<T>(this DbConnection cnn, string  sql, Type effectiveType)
        {
            object? param = null;
            var identity = new Identity(sql,null , cnn, effectiveType);
            var info = GetCacheInfo(identity, true);

            IDbCommand? cmd = null;
            DbDataReader? reader = null;

            ICollection<T> lst = new List<T>();
            bool wasClosed = cnn.State == ConnectionState.Closed;
            try
            {
                cmd = GetCmd(cnn, ref sql);// command.SetupCommand(cnn, info.ParamReader);

                reader = ExecuteReaderWithFlagsFallback(cmd, wasClosed, CommandBehavior.SequentialAccess | CommandBehavior.SingleResult);
                wasClosed = false;
                var tuple = info.Deserializer;
                int hash = identity.GetHashCode();
                if (tuple.Func is null || tuple.Hash != hash)
                {
                    if (reader.FieldCount == 0)
                        return null; //yield break;
                    if (typeof(T) == typeof(Dictionary<string, object>))
                    {
                        tuple = info.Deserializer = new TypeDeserializer(hash, QTypeSerializer.GetDicDeserializer(reader));
                    }
                    else if (typeof(T) == typeof(object))
                    {
                        tuple = info.Deserializer = new TypeDeserializer(hash, QTypeSerializer.SerializeForRep());
                    }
                    else
                    {
                        tuple = info.Deserializer = new TypeDeserializer(hash, QTypeSerializer.GetObjDeserializer(reader, effectiveType));
                    }
                    SetQueryCache(identity, info);
                }
                var func = tuple.Func;
                //var convertToType = Nullable.GetUnderlyingType(effectiveType) ?? effectiveType;
                while (reader.Read())
                {
                    object? val = func(reader);
                    lst.Add((T)val);
                    // yield return GetValue<T>(reader, effectiveType, val);
                }
                //    while (reader.NextResult()) { /* ignore subsequent result sets */ }

                reader.Dispose();
                reader = null;

            }
            finally
            {
                if (reader is not null)
                {
                    if (!reader.IsClosed)
                    {
                        try { cmd?.Cancel(); }
                        catch { }
                    }
                    reader.Dispose();
                }

                cmd?.Dispose();
            }
            return lst;
        }
        [System.Diagnostics.CodeAnalysis.SuppressMessage("ApiDesign", "RS0026:Do not add multiple public overloads with optional parameters", Justification = "Grandfathered")]
        public static ICollection<object> ExecQueryW(this DbConnection cnn, string sql, object? param = null, IDbTransaction? transaction = null, bool buffered = true, int? commandTimeout = null, CommandType? commandType = null)
        {
             var data = _ExecQueryW<object>(cnn,sql, typeof(object));
            return data;// command.Buffered ? data.ToList() : data.ToList();
        }

        private static ICollection<List<dynamic>> _ExecMultiQuery<T>(this DbConnection cnn, string sql, Type effectiveType, bool SingleRes = false)
        {
           
            var identity = new Identity(sql,null , cnn, effectiveType);
            int y = sql.Split(';').Length;
            var info = GetCacheInfo(identity, true, y);

            IDbCommand? cmd = null;
            DbDataReader? reader = null;
            ICollection<List<dynamic>> lst = new List<List<dynamic>>();
            bool wasClosed = cnn.State == ConnectionState.Closed;
            try
            {
                cmd = GetCmd(cnn, ref sql);// command.SetupCommand(cnn, info.ParamReader);
                reader = ExecuteReaderWithFlagsFallback(cmd, wasClosed, SingleRes ? CommandBehavior.SingleResult : (CommandBehavior.SequentialAccess | CommandBehavior.SingleResult));
                int hash = identity.GetHashCode(); ;
                GetDeserializer<T>(ref info, ref hash, effectiveType, reader, identity, true);// tuple.Func;
                int x = 0;
                RaedMultiData(reader, ref info, lst, ref x);
                reader.Dispose();
                reader = null;
            }
            catch (Exception ex)
            {

            }
            finally
            {
                if (reader is not null)
                {
                    if (!reader.IsClosed)
                    {
                        try { cmd?.Cancel(); }
                        catch { }
                    }
                    reader.Dispose();
                }

                cmd?.Dispose();
            }
            return lst;
        }
         static void GetDeserializer<T>(ref CacheInfo info, ref int hash, Type effectiveType, DbDataReader reader, Identity identity, bool Multi)
        {
            var tuple = info.QDeserializer;
            if (tuple.Func is null || tuple.Hash != hash)
            {
                var inf = GetColumn(reader, reader.FieldCount);
                info.inf.Add(inf);
                if (typeof(T) == typeof(QObject ))
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsQObject (inf), inf);
                }
                else if (typeof(T) == typeof(Dictionary<string, object>))
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsDic(inf), inf);
                }
                else if (typeof(T) == typeof(MyExpando) || typeof(T) == typeof(DynamicObject))
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsMyExpando(inf));
                }
                else if (typeof(T) == typeof(ExpandoObject) || typeof(T) == typeof(DynamicObject))
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsExpando(inf));
                }

                else if (typeof(T) == typeof(object))
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsDic(inf), inf);
                }
                else
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetObjDeserializer(reader, typeof(T)));
                }
                SetQueryCache(identity, info);
            }
            //return tuple;

        }
        //static void GetDeserializer<T>(ref CacheInfo info, ref int hash, Type[] effectiveType, DbDataReader reader, Identity identity, bool AddToCache, bool useinf = false)
        //{
        //    var tuple = info.OtherDeserializers?? new Func<DbDataReader, object> [effectiveType.Length ];
        //    for (int i = 0; i < effectiveType.Length; i++)
        //    {
        //        if (tuple[i] is null || tuple[i].Hash is null)
        //        {
        //            var inf = GetColumn(reader, reader.FieldCount);
        //            info.colInfo = (inf);
        //            if (typeof(T) == typeof(Dictionary<string, object>))
        //            {
        //                tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsDic(inf), inf);
        //            }
        //            else if (typeof(T) == typeof(MyExpando) || typeof(T) == typeof(DynamicObject))
        //            {
        //                tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsMyExpando(inf));
        //            }
        //            else if (typeof(T) == typeof(ExpandoObject) || typeof(T) == typeof(DynamicObject))
        //            {
        //                tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsExpando(inf));
        //            }

        //            else if (typeof(T) == typeof(object))
        //            {
        //                tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsDic(inf), inf);
        //            }
        //            else
        //            {
        //                tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetObjDeserializer(reader, typeof(T)));
        //            }
        //            if (AddToCache) SetQueryCache(identity, info);
        //        }
        //        //return tuple;
        //    }
        //}
        static void GetDeserializer<T>(ref CacheInfo info, ref int hash , DbDataReader reader, Identity identity, bool AddToCache)
        {
            var tuple = info.TDeserializer ;
            dynamic func = tuple?.TypeFunc;
            if (tuple is null||   func is null || tuple?.Hash != hash.ToString ())
            {
                var inf = GetColumn(reader, reader.FieldCount);
                info.colInfo = (inf);
               
                tuple =     info.TDeserializer = new QDeserializer(hash.ToString(), inf.Columns, QDeSerializer.QSerializer.GetTypeDeserializerW(reader, inf.Columns, typeof(T)));
                
                if (AddToCache) SetQueryCache(identity, info);
            }
         

        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void GetDeserializer<T>(ref CacheInfo info, ref int hash, Type effectiveType, DbDataReader reader, Identity identity, bool AddToCache, bool useinf = false)
        {
            var tuple = info.QDeserializer;
            dynamic func = tuple.Func ?? tuple.Func2;
            if (func == null) func = tuple.Func3;
            if (func == null) func = info.TDeserializer?.TypeFunc;
             if (tuple.Columns is null || func is null   || tuple.Hash != hash)
            {
                var inf = GetColumn(reader, reader.FieldCount);
                info.colInfo = (inf);
                if (typeof(T) == typeof(QObject))
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsQObject(inf), inf);
                }
                else
               if (typeof(T) == typeof(Dictionary<string, object>))
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsDic(inf), inf);
                }
                else if (typeof(T) == typeof(MyExpando) || typeof(T) == typeof(DynamicObject))
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsMyExpando(inf));
                }
                else if (typeof(T) == typeof(ExpandoObject) || typeof(T) == typeof(DynamicObject))
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsExpando(inf));
                }

                else if (typeof(T) == typeof(object))
                {
                    tuple = info.QDeserializer = new QTypeDeserializer(hash, QTypeSerializer.GetRowAsDic(inf), inf);
                }
                else
                {
                     info.TDeserializer = new QDeserializer(hash.ToString (), inf.Columns , QDeSerializer.QSerializer.GetTypeDeserializerW(reader,inf.Columns , typeof(T)));
                }
                if (AddToCache) SetQueryCache(identity, info);
            }
            //return tuple;

        }
        public static ICollection<List<dynamic>> ExecMultiQuery<T>(this DbConnection cnn, string sql, bool SingleResult = false, IDbTransaction? transaction = null, bool buffered = true, int? commandTimeout = null, CommandType? commandType = null)
        {
            var data = _ExecMultiQuery<T>(cnn, sql, typeof(T));
            return data;
        }
        static void RaedMultiData(DbDataReader reader, ref CacheInfo cacheInfo, ICollection<List<dynamic>> lst, ref int xx)
        {
            try
            {
                var func = cacheInfo.QDeserializer.Func2;
                List<Object> lss = new List<Object>();
                ColInfo? x = cacheInfo.inf.Count == (1 + xx) ? null : cacheInfo.inf?.ElementAtOrDefault(xx);
                if (cacheInfo.inf == null || cacheInfo.inf.Count == 0 || x == null || x.Value.Columns == null)
                {
                    x = GetColumn(reader, reader.FieldCount);
                    cacheInfo.inf.Insert(xx, x.Value);
                }
                while (reader.Read())
                {

                    object? val = func(reader, cacheInfo.inf[xx]);
                    lss.Add(val);
                }
                lst.Add(lss);
                while (reader.NextResult())
                {
                    xx++;
                    RaedMultiData(reader, ref cacheInfo, lst, ref xx);
                }



            } catch (Exception e)
            {

            }

        }
        static IEnumerable<IEnumerable<dynamic>> RaedMultiDataW(DbDataReader reader, QTypeDeserializer deserializer, ICollection<List<dynamic>> lst)
        {

            var func = deserializer.Func;
            List<Object> lss = new List<Object>();
            while (reader.Read())
            {
                object? val = func(reader, deserializer.Columns.Value);
                //yield return val;// GetValue<T>(reader, effectiveType, val);
                lss.Add(val);
            }
            yield return lss;
            lst.Add(lss);
            while (reader.NextResult())
            {
                yield return RaedMultiDataW(reader, deserializer, lst);
            }
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
       internal  static DbCommand GetCmd(DbConnection cn, ref string sql)
        {
            var cmd1 = cn.CreateCommand();
            cmd1.CommandText = sql;
            cmd1.CommandTimeout = 100000;
            cmd1.CommandType = CommandType.Text;
            if (cmd1 is OracleCommand cmd)
            {
                cmd.BindByName = true;
                cmd.RowsToFetchPerRoundTrip = 5000;
                cmd.InitialLONGFetchSize = 1024 * 1024 * 1024;
                cmd.InitialLOBFetchSize = 1024 * 1024 * 1024; ;
                cmd.FetchSize = 1024 * 1024 * 1024;
                return cmd;
            }
            //cmd.Prepare();
            return cmd1;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ColInfo GetColumn(IDataReader dr, int cnt)
        {
            string[] colsnm = QTypeSerializer.GetColsArr(dr, cnt);// new string[cnt];
           
            return new ColInfo(colsnm, null );
        }

        public static IEnumerable<object> GetResAsDic(this DbConnection con, string sql)
        {
            var identity = new Identity(sql, CommandType.Text, con, typeof(object));
            var info = GetCacheInfo(identity, true);


            var command = GetCmd(con, ref sql);
            DbDataReader reader = command.ExecuteReader();
            int hash = identity.GetHashCode(); ;
            GetDeserializer<Dictionary<string, object>>(ref info, ref hash, typeof(Dictionary<string, object>), reader, identity, true);// tuple.Func;

            var deserializer = info.QDeserializer.Func?? info.QDeserializer.Func2;// Deserializer.GenerateDeserializer(reader);
            while (reader.Read())
            {
                yield return (deserializer(reader, info.QDeserializer.Columns.Value));
            }

            reader.Dispose();

        }

        public static IEnumerable<T> FillByRow<T>(this DbConnection con, String sql)
        {
            var identity = new Identity(sql, CommandType.Text, con, typeof(T));
            var info = GetCacheInfo(identity, true);
            var cmd = GetCmd(con, ref sql);
            cmd.CommandTimeout = 100000;
            var dr = cmd.ExecuteReader();
            int cnt = dr.FieldCount;
            int hash = identity.GetHashCode(); ;
            GetDeserializer<T>(ref info, ref hash, typeof(T), dr, identity, true, true);
            var func = info.QDeserializer.Func ?? info.QDeserializer.Func2;

            if (dr.Read())
                do
                {

                    yield return func(dr, info.colInfo.Value);
                } while (dr.Read());
            dr.Close();

        }
         
        //[DebuggerHidden]
         
        public static T GetSingleRow<T>(this DbConnection con, string sql)
        {
            var identity = new Identity(sql, CommandType.Text, con, typeof(T));
            var info = GetCacheInfo(identity, true);
            var cmd = GetCmd(con, ref sql);
            cmd.CommandTimeout = 100000;
            var dr = cmd.ExecuteReader();
            int cnt = dr.FieldCount;
            int hash = identity.GetHashCode(); ;
            GetDeserializer<T>(ref info, ref hash,  dr, identity,true );
            var func = info.TDeserializer .TypeFunc ;
            if (dr.Read())
            {
                T val =(T) func(dr);
                dr.Close();
                return val;
            }
            return default (T );

        }

        public static IEnumerable<object> FillByRow(this DbConnection con, String sql)
        {
            var identity = new Identity(sql, CommandType.Text, con, typeof(object));
            var info = GetCacheInfo(identity, true);
            var cmd = GetCmd(con, ref sql);// new SqlCommand(sql, con);
            cmd.CommandTimeout = 100000;
            var dr = cmd.ExecuteReader();
            int cnt = dr.FieldCount;
            int hash = identity.GetHashCode(); ;
            GetDeserializer<Dictionary<string, object>>(ref info, ref hash, typeof(Dictionary<string, object>), dr, identity, true, true);
            var func = info.QDeserializer.Func?? info.QDeserializer.Func2;// Deserializer.GenerateDeserializer(reader);

            if (dr.Read())
                do
                {
                    //var val = new object[cnt];
                    //dr.GetValues(val);
                    yield return func(dr, info.QDeserializer.Columns.Value);// val.ArrayToDic(ref cols, ref cnt);
                } while (dr.Read());
            dr.Close();

        }
        public static IEnumerable<IEnumerable<dynamic>> ExecMulti<T>(this DbConnection con, String sql)
        {
            string[] xx = sql.Split(';');
            var identity = new Identity(sql, CommandType.Text, con, typeof(T));
            var info = GetCacheInfo(identity, true);
            var cmd = GetCmd(con, ref sql);
            cmd.CommandTimeout = 100000;
            var dr = cmd.ExecuteReader();
            int hash = identity.GetHashCode();
            ColInfo inf = GetColumn(dr, dr.FieldCount);

            GetDeserializer<T>(ref info, ref hash, typeof(T), dr, identity, true);
            var func = info.QDeserializer.Func ?? info.QDeserializer.Func2;

            int x = 0;
            do
            {
                ColInfo? cl = info.inf.ElementAtOrDefault(x);
                if (cl == null || cl.Value.Columns == null)
                {
                    cl = GetColumn(dr, dr.FieldCount);
                    info.inf.Insert(x, cl.Value);
                }

                yield return ReadData(dr, func, info.inf.ElementAtOrDefault(x++)).ToList();
            } while (dr.NextResult());


        }
        static IEnumerable<dynamic> ReadData(DbDataReader reader, Func<DbDataReader, ColInfo, dynamic> func, ColInfo inf)
        {
            while (reader.Read())
            {
                yield return func(reader, inf);
            }


        }
       
        static string GetPrimary(SqlConnection con, string tbl)
        {
            string sql = $@"
            SELECT
             kcu.COLUMN_NAME AS PrimaryKeyColumn
             FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
             JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
             ON tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
             WHERE tc.TABLE_NAME = '{tbl}'
             AND tc.CONSTRAINT_TYPE = 'PRIMARY KEY';";
            var cmd = GetCmd(con, ref sql);
            var dr = cmd.ExecuteReader();dr.Read();
            return dr["PrimaryKeyColumn"].ToString();
        }
        
        public static List<T> GetDataWithChild<T>(this SqlConnection con, string sql, Type[]IncludeTypes )
        {
            var cmd = GetCmd(con, ref sql);
            cmd.CommandTimeout = 100000;
            var dr = cmd.ExecuteReader();
            int cnt = dr.FieldCount;
            List<T> fathers = new List<T>();
            List<ser> lstfunc = new List<ser>(IncludeTypes.Length);
            var func1 = QTypeSerializer.GetObjDeserializer(dr, typeof(T));
            string key = GetPrimary(con,typeof(T).Name);
            Dictionary<long, T> fathersDict = new Dictionary<long, T>();

            for (int i = 0; i < IncludeTypes.Length; i++){
                lstfunc.Add(new ser {Method = typeof(T).GetProperty(IncludeTypes[i].Name).PropertyType.GetMethod("Add"), Property =typeof(T).GetProperty(IncludeTypes[i].Name), Func = QTypeSerializer.GetObjDeserializer(dr, IncludeTypes[i]),Key=key  });
            }
            while (dr.Read())
            {
 
                 
                var father =(T) func1(dr);
                long Key = (long)(father.getProp(key));
                for (int i = 0; i < IncludeTypes.Length; i++)
                {

                    var child = lstfunc[i].Func(dr);
                  
                    if (!fathersDict.TryGetValue(Key, out var existingFather))
                    {
                        existingFather = father;
                        fathersDict[Key] = existingFather;
                        fathers.Add(existingFather);
                    }
                    if(lstfunc[i].Property != null)
                    {
                        //var collection = lstfunc[i].Property.GetValue(father) as System.Collections.IEnumerable  ;

                        if (lstfunc[i].Property.GetValue(father) == null)
                        {
                            var listType = typeof(List<>).MakeGenericType(IncludeTypes[i]);
                            var newList = Activator.CreateInstance(listType);
                            lstfunc[i].Property.SetValue(father, newList);
                            //collection = newList as IEnumerable ;
                        }

                        //var addMethod = property.PropertyType.GetMethod("Add");
                        lstfunc[i].Method.Invoke(lstfunc[i].Property.GetValue(father), new object[] { child });
                    }
               
                }
                
            }
            dr.Close();

            return fathers ;
        }

        public static List<T> GetDirectData<T>(this DbConnection con, String sql, DbTransaction? Transaction = null)
        {
            var identity = new Identity(sql, CommandType.Text, con, typeof(T));
            var info = GetCacheInfo(identity, true);

            var cmd = GetCmd(con, ref sql);
            if (Transaction != null) cmd.Transaction = Transaction;
            cmd.CommandTimeout = 100000;
            var dr = cmd.ExecuteReader();
            int cnt = dr.FieldCount;
            int hash = identity.GetHashCode();
            List<T> lst = new List<T>(1000);
            GetDeserializer<T>(ref info, ref hash, typeof(T), dr, identity, true, true);
            dynamic func = info.QDeserializer.Func3;
            bool isTypeclass = true;
            if (func == null)
            {
                isTypeclass = false;
                func = info.QDeserializer.Func ?? info.QDeserializer.Func2;
                if (func == null) { func = info.TDeserializer.TypeFunc; isTypeclass = true; }
            }
            while (dr.Read())
            {
                object val =isTypeclass ?func(dr): func(dr, info.colInfo.Value );
                lst.Add((T)val);
            }
            dr.Close();

            return lst;
        }
        public static IEnumerable <T> GetDirectDataW<T>(this DbConnection con, String sql, DbTransaction? Transaction = null)
        {
            var identity = new Identity(sql, CommandType.Text, con, typeof(T));
            var info = GetCacheInfo(identity, true);

            var cmd = GetCmd(con, ref sql);
            if (Transaction != null) cmd.Transaction = Transaction;
            cmd.CommandTimeout = 100000;
            var dr = cmd.ExecuteReader();
            int cnt = dr.FieldCount;
            int hash = identity.GetHashCode();
            List<T> lst = new List<T>(1000);
            GetDeserializer<T>(ref info, ref hash, typeof(T), dr, identity, true, true);
            dynamic func = info.QDeserializer.Func3;
            bool isTypeclass = true;
            if (func == null)
            {
                isTypeclass = false;
                func = info.QDeserializer.Func ?? info.QDeserializer.Func2;
            }
            while (dr.Read())
            {
                object val = isTypeclass ? func(dr) : func(dr, info.colInfo.Value);

                yield return (T)val ;//lst.Add((T)val);
            }
            dr.Close();

            //return lst;
        }

    }

    public class xx
    {
        public string[] Cols { get; set; }
        public string[] PropNm { get; set; }

        public PropertyInfo[] Props { get; set; }

        public dynamic Obj { get; set; }

    }

    internal  static class QTypeSerializer
    {
         
        public static Func<DbDataReader, string[],string[], PropertyInfo[],T > SeriaLizeToType<T>()
        {
            return (DbDataReader reader, string []cols, string[] prp, PropertyInfo[]props) =>
            {
                return reader.SerializeTo <T>(cols,prp,props);
            };
        }
        public static Func<IDataReader ,dynamic > SeriaLizeToFType<T>()
        {
            return (IDataReader  reader) =>
            {
                return reader.SerializeTo<T>();// (cols, props);
            };
        }
        public static Func<DbDataReader,ColInfo , dynamic> GetRowAsExpando(ColInfo inf)
        {
            return (DbDataReader rdr,ColInfo info) =>
            {
                int cnt = rdr.FieldCount;
                var val = new object[cnt];
                rdr.GetValues(val);
                dynamic e = new ExpandoObject();
                var d = (IDictionary<string, object>)e;// (cnt);
                for (int i = 0; i < cnt; i++)
                    d.Add(info.Columns[i], val[i]);
                return e;


            };
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public    static string [] GetColsArr(IDataReader dr, int cnt)
        {
            int i = 0;
            int num3 = 0, num2 = 1;
            var dictionary = new string [cnt];

            for (i = 0; i < (cnt & -8); i += 8)

            {
                dictionary[num3] = dr.GetName (num3);
                dictionary[num3 + num2] = dr.GetName(num3 + num2);
                dictionary[num3 + num2 * 2] = dr.GetName(num3 + num2 * 2);
                dictionary[num3 + num2 * 3] = dr.GetName(num3 + num2 * 3);
                dictionary[num3 + num2 * 4] = dr.GetName(num3 + num2 * 4);
                dictionary[num3 + num2 * 5] = dr.GetName(num3 + num2 * 5);
                dictionary[num3 + num2 * 6] = dr.GetName(num3 + num2 * 6);
                dictionary[num3 + num2 * 7] = dr.GetName(num3 + num2 * 7);
                num3 += num2 * 8;

            }
            if (i < (cnt & -4))
            {
                dictionary[num3] = dr.GetName(num3);
                dictionary[num3 + num2] = dr.GetName(num3 + num2);
                dictionary[num3 + num2 * 2] = dr.GetName(num3 + num2 * 2);
                dictionary[num3 + num2 * 3] = dr.GetName(num3 + num2 * 3);

                num3 += num2 * 4;
                i += 4;
            }
            for (; i < cnt; i++)
            {
                dictionary[num3] = dr.GetName(num3);
                num3 += num2;
            }
            return (dictionary);


        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public   static  object[] GetObArr(IDataReader dr, int cnt)
        {
            int i = 0;
            int num3 = 0, num2 = 1;
            var dictionary = new object[cnt];

            for (i = 0; i < (cnt & -8); i += 8)

            {
                dictionary[num3] = dr.GetValue(num3);
                dictionary[num3 + num2] = dr.GetValue(num3 + num2);
                dictionary[num3 + num2 * 2] = dr.GetValue(num3 + num2 * 2);
                dictionary[num3 + num2 * 3] = dr.GetValue(num3 + num2 * 3);
                dictionary[num3 + num2 * 4] = dr.GetValue(num3 + num2 * 4);
                dictionary[num3 + num2 * 5] = dr.GetValue(num3 + num2 * 5);
                dictionary[num3 + num2 * 6] = dr.GetValue(num3 + num2 * 6);
                dictionary[num3 + num2 * 7] = dr.GetValue(num3 + num2 * 7);
                num3 += num2 * 8;

            }
            if (i < (cnt & -4))
            {
                dictionary[num3] = dr.GetValue(num3);
                dictionary[num3 + num2] = dr.GetValue(num3 + num2);
                dictionary[num3 + num2 * 2] = dr.GetValue(num3 + num2 * 2);
                dictionary[num3 + num2 * 3] = dr.GetValue(num3 + num2 * 3);

                num3 += num2 * 4;
                i += 4;
            }
            for (; i < cnt; i++)
            {
                dictionary[num3] = dr.GetValue(num3);
                num3 += num2;
            }
            return (dictionary);


        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
       public  static   Dictionary<string, object> GetDicObj(IDataReader dr, int cnt)
        {
            int i = 0;
            int num3 = 0, num2 = 1;
            var dictionary = new Dictionary<string, object>(cnt);
            for (i = 0; i < (cnt & -16); i += 16)
            {
                dictionary[dr.GetName(num3)] = dr.GetValue(num3);
                dictionary[dr.GetName(num3 + num2)] = dr.GetValue(num3 + num2);
                dictionary[dr.GetName(num3 + num2 * 2)] = dr.GetValue(num3 + num2 * 2);
                dictionary[dr.GetName(num3 + num2 * 3)] = dr.GetValue(num3 + num2 * 3);
                dictionary[dr.GetName(num3 + num2 * 4)] = dr.GetValue(num3 + num2 * 4);
                dictionary[dr.GetName(num3 + num2 * 5)] = dr.GetValue(num3 + num2 * 5);
                dictionary[dr.GetName(num3 + num2 * 6)] = dr.GetValue(num3 + num2 * 6);
                dictionary[dr.GetName(num3 + num2 * 7)] = dr.GetValue(num3 + num2 * 7);
                dictionary[dr.GetName(num3 + num2 * 8)] = dr.GetValue(num3 + num2 * 8);
                dictionary[dr.GetName(num3 + num2 * 9)] = dr.GetValue(num3 + num2 * 9);
                dictionary[dr.GetName(num3 + num2 * 10)] = dr.GetValue(num3 + num2 * 10);
                dictionary[dr.GetName(num3 + num2 * 11)] = dr.GetValue(num3 + num2 * 11);
                dictionary[dr.GetName(num3 + num2 * 12)] = dr.GetValue(num3 + num2 * 12);
                dictionary[dr.GetName(num3 + num2 * 13)] = dr.GetValue(num3 + num2 * 13);
                dictionary[dr.GetName(num3 + num2 * 14)] = dr.GetValue(num3 + num2 * 14);
                dictionary[dr.GetName(num3 + num2 * 15)] = dr.GetValue(num3 + num2 * 15);
                num3 += num2 * 16;
            }
            //for (i = 0; i < (cnt & -8); i += 8)
            if (i < (cnt & -8))
            {
                dictionary[dr.GetName(num3)] = dr.GetValue(num3);
                dictionary[dr.GetName(num3 + num2)] = dr.GetValue(num3 + num2);
                dictionary[dr.GetName(num3 + num2 * 2)] = dr.GetValue(num3 + num2 * 2);
                dictionary[dr.GetName(num3 + num2 * 3)] = dr.GetValue(num3 + num2 * 3);
                dictionary[dr.GetName(num3 + num2 * 4)] = dr.GetValue(num3 + num2 * 4);
                dictionary[dr.GetName(num3 + num2 * 5)] = dr.GetValue(num3 + num2 * 5);
                dictionary[dr.GetName(num3 + num2 * 6)] = dr.GetValue(num3 + num2 * 6);
                dictionary[dr.GetName(num3 + num2 * 7)] = dr.GetValue(num3 + num2 * 7);
                num3 += num2 * 8; i += 8;
            }
            if (i < (cnt & -4))
            {
                dictionary[dr.GetName(num3)] = dr.GetValue(num3);
                dictionary[dr.GetName(num3 + num2)] = dr.GetValue(num3 + num2);
                dictionary[dr.GetName(num3 + num2 * 2)] = dr.GetValue(num3 + num2 * 2);
                dictionary[dr.GetName(num3 + num2 * 3)] = dr.GetValue(num3 + num2 * 3);

                num3 += num2 * 4;
                i += 4;
            }
            for (; i < cnt; i++)
            {
                dictionary[dr.GetName(num3)] = dr.GetValue(num3);
                num3 += num2;
            }
            return (dictionary);


        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Dictionary<string, object> GetDicObj(string[]cols,object []vals, int cnt)
        {
            int i = 0;
            int num3 = 0, num2 = 1;
            var dictionary = new Dictionary<string, object>(cnt);
            for (i = 0; i < (cnt & -16); i += 16)
            {
                dictionary[cols[num3]] = vals[num3];
                dictionary[cols[num3 + num2]] = vals[num3 + num2];
                dictionary[cols[num3 + num2 * 2]] = vals[num3 + num2 * 2];
                dictionary[cols[num3 + num2 * 3]] = vals[num3 + num2 * 3];
                dictionary[cols[num3 + num2 * 4]] = vals[num3 + num2 * 4];
                dictionary[cols[num3 + num2 * 5]] = vals[num3 + num2 * 5];
                dictionary[cols[num3 + num2 * 6]] = vals[num3 + num2 * 6];
                dictionary[cols[num3 + num2 * 7]] = vals[num3 + num2 * 7];
                dictionary[cols[num3 + num2 * 8]] = vals[num3 + num2 * 8];
                dictionary[cols[num3 + num2 * 9]] = vals[num3 + num2 * 9];
                dictionary[cols[num3 + num2 * 10]] = vals[num3 + num2 * 10];
                dictionary[cols[num3 + num2 * 11]] = vals[num3 + num2 * 11];
                dictionary[cols[num3 + num2 * 12]] = vals[num3 + num2 * 12];
                dictionary[cols[num3 + num2 * 13]] = vals[num3 + num2 * 13];
                dictionary[cols[num3 + num2 * 14]] = vals[num3 + num2 * 14];
                dictionary[cols[num3 + num2 * 15]] = vals[num3 + num2 * 15];
                num3 += num2 * 16;
            }
            //for (i = 0; i < (cnt & -8]; i += 8)
            if (i < (cnt & -8))
            {
                dictionary[cols[num3]] = vals[num3];
                dictionary[cols[num3 + num2]] = vals[num3 + num2];
                dictionary[cols[num3 + num2 * 2]] = vals[num3 + num2 * 2];
                dictionary[cols[num3 + num2 * 3]] = vals[num3 + num2 * 3];
                dictionary[cols[num3 + num2 * 4]] = vals[num3 + num2 * 4];
                dictionary[cols[num3 + num2 * 5]] = vals[num3 + num2 * 5];
                dictionary[cols[num3 + num2 * 6]] = vals[num3 + num2 * 6];
                dictionary[cols[num3 + num2 * 7]] = vals[num3 + num2 * 7];
                num3 += num2 * 8; i += 8;
            }
            if (i < (cnt & -4))
            {
                dictionary[cols[num3]] = vals[num3];
                dictionary[cols[num3 + num2]] = vals[num3 + num2];
                dictionary[cols[num3 + num2 * 2]] = vals[num3 + num2 * 2];
                dictionary[cols[num3 + num2 * 3]] = vals[num3 + num2 * 3];

                num3 += num2 * 4;
                i += 4;
            }
            for (; i < cnt; i++)
            {
                dictionary[cols[num3]] = vals[num3];
                num3 += num2;
            }
            return (dictionary);


        }


        public static Func<IDataReader, ColInfo , dynamic> GetRowAsMyExpando(ColInfo inf)
        {
            return (IDataReader  rdr, ColInfo info) =>
            {
                int cnt = rdr.FieldCount;
                var val = new object[cnt];
                rdr.GetValues(val);
                 
                return new MyExpando (GetDicObj (info.Columns,val,cnt));


            };
        }
        public static Func<IDataReader, ColInfo, dynamic> GetRowAsQObject(ColInfo inf)
        {
            return (IDataReader rdr, ColInfo info) =>
            {
                int cnt = rdr.FieldCount;
                var val = new object[cnt];
                rdr.GetValues(val);

                return new QObject(val, info.Columns); 


            };
        }
        public static Func<DbDataReader,ColInfo ,   dynamic > GetRowAsDic(ColInfo inf)
        {
            return (DbDataReader rdr , ColInfo info) =>
            {
                int cnt = rdr.FieldCount;
                var val = new object[cnt];
                rdr.GetValues(val);
                //var d = new Dictionary<string, object>(cnt);
                //for (int i = 0; i < cnt; i++)
                //    d.Add(info.Columns[i], val[i]);
                return GetDicObj (rdr,cnt);
                 

            };
        }
        public static Func<DbDataReader, dynamic> GetDynamicSerializer(DbDataReader reader)
        {
            var dynamicMethod = new DynamicMethod("Serialize" + Guid.NewGuid(), typeof(object), new[] { typeof(DbDataReader) }, true);
            var il = dynamicMethod.GetILGenerator();

            var result = il.DeclareLocal(typeof(IDictionary<string, object>));
            il.Emit(OpCodes.Newobj, typeof(ExpandoObject).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, result);

            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Castclass, typeof(ExpandoObject));
            il.Emit(OpCodes.Stloc, result);

            var addMethod = typeof(IDictionary<string, object>).GetMethod("Add");
            int len = reader.FieldCount;
            for (int i = 0; i < len; i++)
            {
                var endIfLabel = il.DefineLabel();

                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("IsDBNull"));
                il.Emit(OpCodes.Brtrue, endIfLabel);

                il.Emit(OpCodes.Ldloc, result);
                il.Emit(OpCodes.Ldstr, "replace_with_column_name"); // replace with the actual column name
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("GetValue"));
                il.Emit(OpCodes.Callvirt, addMethod);

                il.MarkLabel(endIfLabel);
            }

            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Castclass, typeof(object));
            il.Emit(OpCodes.Ret);

            var funcType = typeof(Func<DbDataReader, object>);
            return (Func<DbDataReader, dynamic>)dynamicMethod.CreateDelegate(funcType);
        }

        public static Func<DbDataReader, dynamic  > SerializeForDynamic()
        {
            return (DbDataReader reader) =>
            {
                //var res = new ExpandoObject();
                //var result=(IDictionary<string, object>)res;

                //for (int i = 0; i < reader.FieldCount; i++)
                //{

                //    result.Add(reader.GetName(i), reader.GetValue(i));
                //}

                return reader.RecordToExpando();// result  ;
            };
        }

        public static Func<DbDataReader, object> SerializeForRep()
        {
            return (DbDataReader reader) =>
            {
                //var result = new Dictionary<string, object>();

                //for (int i = 0; i < reader.FieldCount; i++)
                //{

                //    result.Add(reader.GetName(i), reader.GetValue(i));
                //}

                return reader.RecordToDic();// result;
            };
        }
        public static Func<DbDataReader, object> SerializeToMyEx()
        {
            return (DbDataReader reader) =>
            {
                 
                return reader.RecordToMExpano();
            };
        }
        public unsafe static Func<IDataReader, string[], MyExpando> GetRowAsMyExpandoPEx()
        {
            return (IDataReader rdr, string[] info) =>
            {
                int cnt = rdr.FieldCount;
                var val = new object[cnt];
                rdr.GetValues(val);
                //Dictionary<string, object> dict = new Dictionary<string, object>(cnt);

                //fixed (object* ptr = val)
                //{
                //    fixed (string* clptr = info)
                //    {
                //        for (int i = 0; i < val.Length; i++)
                //        {
                //            string* clll = clptr + i;
                //            Object* current = ptr + i;
                //            dict[*clll] = *current;
                //        }
                //    }
                //}
                return new MyExpando(GetDicObj (info,val ,cnt ) );
            };
        }
        public static Func<IDataReader,  string[], MyExpando> GetRowAsMyExpandoEx()
        {
            return (IDataReader rdr,  string[] info) =>
            {
                int cnt = rdr.FieldCount;
                var val = new object[cnt];
                rdr.GetValues(val);
                //var d = new Dictionary<string, object>(cnt);
                //for (int i = 0; i < cnt; i++)
                //{
                //    d.Add(info[i], val[i]);
                //}
                return new MyExpando(GetDicObj (info,val,cnt ));
            };
        }
        public static Func<IDataReader,  dynamic   > GetFRowAsMyExpandoEx()
        {
            return static (IDataReader rdr  ) =>
            {
                int cnt = rdr.FieldCount;
                string []cols=new  string [cnt];
                var d = new Dictionary<string, object>(cnt);
                for (int i = 0; i < cnt; i++)
                {
                    cols[i] = rdr.GetName(i);
                    d.Add(rdr.GetName(i), rdr.GetValue(i));
                }
                return new {Item1= cols,Item2= new MyExpando(d) };
            };
        }
        public static Func<IDataReader, dynamic> GetFRowAsMyExpandoExW()
        {
            return static (IDataReader rdr) =>
            {
                int cnt = rdr.FieldCount;
                string[] cols = new string[cnt];
                var d = new Dictionary<string, object>(cnt);
                for (int i = 0; i < cnt; i++)
                {
                    cols[i] = rdr.GetName(i);
                    d.Add(rdr.GetName(i), rdr.GetValue(i));
                }
                return new { Item1 = cols, Item2 =  d };
            };
        }
        public static Func<IDataReader, string[], dynamic > GetRowAsMyExpandoExW()
        {
            return (IDataReader rdr, string[] info) =>
            {
                int cnt = rdr.FieldCount;
                var val = new object[cnt];
                rdr.GetValues(val);
                return GetDicObj(info, val, cnt);
               
            };
        }

        public static Func<DbDataReader, object> SerializeTo(Type type, ColInfo info)
        {
            return (DbDataReader reader) =>
            {

                return reader.RecordToType(type );
            };
        }



        public    static Func<DbDataReader, object  > GetObjDeserializer(DbDataReader reader, Type type)
        {
            //return (DbDataReader reader) =>
            {
                int startBound = 0; int length = -1;
                if (length == -1)
                {
                    length = reader.FieldCount - startBound;
                }

                if (reader.FieldCount <= startBound)
                {
                    throw new InvalidOperationException("Invalid start bound or field count.");
                }

                var dynamicMethod = new DynamicMethod("Deserialize" + Guid.NewGuid(), typeof (object ), new[] { typeof(DbDataReader) }, typeof (Qsm.QTools.Oracle.Mapper.QMapper ).Module);
                var il = dynamicMethod.GetILGenerator();

                var constructor = type.GetConstructor(Type.EmptyTypes);
                if (constructor == null)
                {
                    throw new InvalidOperationException("Type must have a parameterless constructor.");
                }

                var result = il.DeclareLocal(type);
                il.Emit(OpCodes.Newobj, constructor);
                il.Emit(OpCodes.Stloc, result);

                for (int i = startBound; i < startBound + length; i++)
                {
                    var property = type.GetProperty(reader.GetName(i), BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (property == null || !property.CanWrite) continue;

                    var endIfLabel = il.DefineLabel();
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldc_I4, i);
                    il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("IsDBNull"));
                    il.Emit(OpCodes.Brtrue, endIfLabel);

                    il.Emit(OpCodes.Ldloc, result);
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldc_I4, i);
                    il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("GetValue"));
                    il.Emit(OpCodes.Unbox_Any, property.PropertyType);
                    il.Emit(OpCodes.Callvirt, property.GetSetMethod());
                    il.MarkLabel(endIfLabel);
                }

                il.Emit(OpCodes.Ldloc, result);
                il.Emit(OpCodes.Ret);

                var funcType = typeof(Func<,>).MakeGenericType(typeof(DbDataReader), typeof (object ) );
                return   (Func<DbDataReader, object   >)dynamicMethod.CreateDelegate(funcType);
            };
        }
     
        public static Func<DbDataReader, string[],  PropertyInfo[], MethodInfo[] , dynamic   > GetTypeDeserializerW<T>(DbDataReader reader,string []cols,PropertyInfo[]props,MethodInfo []mth,  int startBound = 0, int length = -1, bool returnNullIfFirstMissing = false)
        {
            if (length == -1)
            {
                length = reader.FieldCount - startBound;
            }

            if (reader.FieldCount <= startBound)
            {
                throw new InvalidOperationException("Invalid start bound or field count.");
            }

            var type = typeof(T);
            var dynamicMethod = new DynamicMethod("DeserializeW" + Guid.NewGuid(), type, new[] { typeof(DbDataReader),typeof (string[]),  typeof(PropertyInfo[]),typeof ( MethodInfo[]) }, true);
            var il = dynamicMethod.GetILGenerator();

            var constructor = type.GetConstructor(Type.EmptyTypes);
            if (constructor == null)
            {
                throw new InvalidOperationException("Type must have a parameterless constructor.");
            }
             
            var result = il.DeclareLocal(type);
            il.Emit(OpCodes.Newobj, constructor);
            il.Emit(OpCodes.Stloc, result);//val.GetValue ()
            
            //var fy= typeof(Array []).GetMethod("GetValue",new Type[] {typeof(int )});
            var gt = typeof(DbDataReader).GetMethod("IsDBNull");
            var sst = typeof(DbDataReader).GetMethod("GetValue");
            for (int i = startBound; i < startBound + length; i++)
            {
                try
                {
                    var property = props[i];
                    var meth = mth[i];
                    if (property == null || !property.CanWrite) continue;

                    var endIfLabel = il.DefineLabel();
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldc_I4, i);
                    il.Emit(OpCodes.Callvirt, gt);
                    il.Emit(OpCodes.Brtrue, endIfLabel);

                    il.Emit(OpCodes.Ldloc, result);
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldc_I4, i);
                    il.Emit(OpCodes.Callvirt, sst);
                    il.Emit(OpCodes.Unbox_Any   /*Unbox_Any*/, property.PropertyType);
                    il.Emit(OpCodes.Callvirt, meth);// property.GetSetMethod());
                    il.MarkLabel(endIfLabel);
                }catch { continue; }
            }

            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Ret);

            var funcType = Expression.GetFuncType(typeof(DbDataReader), typeof( string[]), typeof (PropertyInfo[]), typeof(MethodInfo[]) , type);
            return (Func<DbDataReader,string[], PropertyInfo[],  MethodInfo[], dynamic >)dynamicMethod.CreateDelegate(funcType);
        }
        public static Func<DbDataReader,  dynamic > GetTypeDeserializerWX<T>(DbDataReader reader,out string[] cols,out string[] prp,out PropertyInfo[] props , int startBound = 0, int length = -1, bool returnNullIfFirstMissing = false)
        {
            if (length == -1)
            {
                length = reader.FieldCount - startBound;
            }

            if (reader.FieldCount <= startBound)
            {
                throw new InvalidOperationException("Invalid start bound or field count.");
            }

            var type = typeof(T);
            var dynamicMethod = new DynamicMethod("DeserializeW" + Guid.NewGuid(),type , new[] { typeof(DbDataReader) }, true);
            var il = dynamicMethod.GetILGenerator();

            var constructor = type.GetConstructor(Type.EmptyTypes);
            if (constructor == null)
            {
                throw new InvalidOperationException("Type must have a parameterless constructor.");
            }

            var result = il.DeclareLocal(type);
            il.Emit(OpCodes.Newobj, constructor);
            il.Emit(OpCodes.Stloc, result);
             cols=new  string [length];
            props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
             prp = props.Select(a => a.Name).ToArray();
            for (int i = startBound; i < startBound + length; i++)
            {
                cols[i] = reader.GetName(i);
                int indx = Array.IndexOf(prp, cols[i]);
                var property = props[indx];//  type.GetProperty(reader.GetName(i), BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (property == null || !property.CanWrite) continue;

                var endIfLabel = il.DefineLabel();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("IsDBNull"));
                il.Emit(OpCodes.Brtrue, endIfLabel);

                il.Emit(OpCodes.Ldloc, result);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("GetValue"));
                il.Emit(OpCodes.Unbox_Any, property.PropertyType);
                il.Emit(OpCodes.Callvirt, property.GetSetMethod());
                il.MarkLabel(endIfLabel);
            }
           
            il.Emit(OpCodes.Ldloc   , result );
           
            il.Emit(OpCodes.Ret);

            var funcType = Expression.GetFuncType(typeof(DbDataReader),type  );
            return (Func<DbDataReader , dynamic >)dynamicMethod.CreateDelegate(funcType);
        }
        public static Func<DbDataReader, T > GetTypeDeserializer<T>(DbDataReader reader, int startBound = 0, int length = -1, bool returnNullIfFirstMissing = false)  
        {
            if (length == -1)
            {
                length = reader.FieldCount - startBound;
            }

            if (reader.FieldCount <= startBound)
            {
                throw new InvalidOperationException("Invalid start bound or field count.");
            }

            var type = typeof(T);
            var dynamicMethod = new DynamicMethod("DeserializeW" + Guid.NewGuid(), type, new[] { typeof(DbDataReader) }, true);
            var il = dynamicMethod.GetILGenerator();

            var constructor = type.GetConstructor(Type.EmptyTypes);
            if (constructor == null)
            {
                throw new InvalidOperationException("Type must have a parameterless constructor.");
            }

            var result = il.DeclareLocal(type);
            il.Emit(OpCodes.Newobj, constructor);
            il.Emit(OpCodes.Stloc, result);

            for (int i = startBound; i < startBound + length; i++)
            {
                var property = type.GetProperty(reader.GetName(i), BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (property == null || !property.CanWrite) continue;

                var endIfLabel = il.DefineLabel();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("IsDBNull"));
                il.Emit(OpCodes.Brtrue, endIfLabel);

                il.Emit(OpCodes.Ldloc, result);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("GetValue"));
                il.Emit(OpCodes.Unbox_Any, property.PropertyType);
                il.Emit(OpCodes.Callvirt, property.GetSetMethod());
                il.MarkLabel(endIfLabel);
            }

            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Ret);

            var funcType = Expression.GetFuncType(typeof(DbDataReader), type);
            return (Func<DbDataReader, T >)dynamicMethod.CreateDelegate(funcType);
        }
        public static Func<DbDataReader, Dictionary<string, object>> GetDicDeserializer(DbDataReader reader, int startBound = 0, int length = -1, bool returnNullIfFirstMissing = false)
        {
            if (length == -1)
            {
                length = reader.FieldCount - startBound;
            }

            if (reader.FieldCount <= startBound)
            {
                throw new InvalidOperationException("Invalid start bound or field count.");
            }

            var method = new DynamicMethod("DeserializeRow" + Guid.NewGuid(), typeof(Dictionary<string, object>), new[] { typeof(DbDataReader) }, true);
            var il = method.GetILGenerator();

            il.DeclareLocal(typeof(Dictionary<string, object>));
            il.Emit(OpCodes.Newobj, typeof(Dictionary<string, object>).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc_0);

            for (int i = startBound; i < startBound + length; i++) //for (int i = 0; i < reader.FieldCount; i++)
            {
                il.Emit(OpCodes.Ldloc_0); // Load dictionary
                il.Emit(OpCodes.Ldstr, reader.GetName(i)); // Load key
                il.Emit(OpCodes.Ldarg_0); // Load IDataReader
                il.Emit(OpCodes.Ldc_I4, i); // Load column index
                il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("GetValue")); // Get value
                il.Emit(OpCodes.Callvirt, typeof(Dictionary<string, object>).GetMethod("Add")); // Add to dictionary
            }

            il.Emit(OpCodes.Ldloc_0); // Load dictionary
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, Dictionary<string, object>>)method.CreateDelegate(typeof(Func<DbDataReader, Dictionary<string, object>>));
        }
        public   static  IEnumerable<object> ToListObject(this List<MyExpando> val)
        {
            for(int i = 0; i < val.Count; i++)
            {
                yield return val[i].ToDictionary();
            }
        }
    }

    public class ser
    {
        public  MethodInfo Method { get; set; }
        public PropertyInfo Property { get; set; }
        public Func<DbDataReader, object> Func{get;set;}
        public string Key{get;set;}
    }
}

