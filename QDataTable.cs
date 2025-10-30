using Oracle.ManagedDataAccess.Client;
using Qsm.QTools.Oracle.Dynamic;
using Qsm.QTools.Oracle.QDeSerializer;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Qsm.QTools.Oracle.Mapper
{
   public  readonly struct DynamicObj
    {
        readonly object[] _value;
        readonly string[] cols;
        internal readonly  int Count;
        public DynamicObj(object[] value, string[] cl)
        {
            _value = value;
             cols = cl;  
            //Count = cl.Length;
        }
    }
    #region QDataTable  

    [Serializable]
    public unsafe class QDataTable :/*MarshalByValueComponent*/ MarshalByRefObject, IEnumerable, IEnumerable<QObject>
    {
        #region classinfo
        internal readonly struct ClassInfo
        {
            public readonly string[]? Columns;
            public readonly PropertyInfo[] props;
            public readonly MethodInfo[] Methods;
            public readonly Type[] prpType;
            public ClassInfo(string[] cl, PropertyInfo[] inf, MethodInfo[] mt)
            {
                Columns = cl;
                props = inf;
                Methods = mt;
            }
        }
        internal class ChildProp
        {
            public MethodInfo Method { get; set; }
            public PropertyInfo Property { get; set; }
            public Func<DbDataReader, object> Func { get; set; }
            public string Key { get; set; }
            public ClassInfo classInfo { get; set; }
        }
        #endregion
        #region Helpers
        [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
        internal sealed class NotNullWhenAttribute : Attribute
        {
            public NotNullWhenAttribute(bool returnValue) => ReturnValue = returnValue;

            public bool ReturnValue { get; }
        }
        #endregion
        #region QDeserializer
        internal class QDeserializer
        {
            public readonly string Hash;
            public Func<DbDataReader, string[], dynamic> FuncEx;
            public Func<DbDataReader, dynamic> FirstRFuncEx;
            public Func<DbDataReader, dynamic> FirstRFuncExOra;
            public Func<DbDataReader,  object> TypeFunc;
            public readonly Func<DbDataReader, string[], dynamic>[] MultiFuncEx;
            public Func<DbDataReader, object[], int> ReadValues;
            public PropertyInfo[] props;
            public MethodInfo[] Methods;
            public Func<object[], string[], QObject> CreateIns;
            public Func<int, object[]> CreateArr;
            public string[]? Columns;
            public List<ChildProp>? childProps;
            public long BufferSize;
            public bool FirstRow;
            public RefCursorBuilder CursorBuilder;
            public QDeserializer(string hash, string[]? Cols)
            {
                FirstRow = true;
                Hash = hash;
                FuncEx = QSerializer.GetRowAsQObject();
                Columns = Cols;
                FirstRFuncEx = QSerializer.GetFRowAsQobject();
            }
            public QDeserializer(string hash, string[]? Cols, dynamic? Func1, dynamic? Func2)
            {
                FirstRow = true;
                Hash = hash;
                FuncEx = Func1;// QTypeSerializer.GetRowAsMyExpandoEx();
                Columns = Cols;
                FirstRFuncEx = Func2;// QTypeSerializer.GetFRowAsMyExpandoEx();
            }
            public QDeserializer(string hash, string[]? col, dynamic? Func1)
            {
                FirstRow = true;
                Hash = hash;
                TypeFunc  = Func1;

            }
            private int hitCount;

            //public object[][] Buffer { get;   set; }

            public int GetHitCount() { return Interlocked.CompareExchange(ref hitCount, 0, 0); }
            public void RecordHit() { Interlocked.Increment(ref hitCount); }
        }
        #endregion
        #region cache
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, QDeserializer> _queryCache = new();
        private static bool TryGetQueryCache(string key, [NotNullWhen(true)] out QDeserializer? value)
        {
            if (_queryCache.TryGetValue(key, out value!))
            {
                value.RecordHit();
                return true;
            }
            value = null;
            return false;
        }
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

        private const int COLLECT_PER_ITEMS = 1000, COLLECT_HIT_COUNT_MIN = 0;
        private static int collect;

        internal static void SetQueryCache(string key, QDeserializer value)
        {
            if (Interlocked.Increment(ref collect) == COLLECT_PER_ITEMS)
            {
                CollectCacheGarbage();
            }
            _queryCache[key] = value;
        }
        internal static QDeserializer GetCacheInfo(ref string identity, ref string sql, ref DbDataReader dr, ref int cnt)
        {
            if (!TryGetQueryCache(identity, out QDeserializer? info))
            {
                info = new QDeserializer(identity, GetColumnW(ref dr, ref cnt));
                SetQueryCache(identity, info);
            }
            return info;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static QDeserializer GetCacheInfo(ref string identity, string[]? cl, dynamic? func1)
        {
            if (!TryGetQueryCache(identity, out QDeserializer? info))
            {
                info = new QDeserializer(identity, cl, func1);
                SetQueryCache(identity, info);
            }
            return info;
        }
        internal static QDeserializer GetCacheInfo(ref string identity, dynamic? func1, dynamic? func2)
        {
            if (!TryGetQueryCache(identity, out QDeserializer? info))
            {
                info = new QDeserializer(identity, null, func1, func2);
                SetQueryCache(identity, info);
            }
            return info;
        }
        internal static QDeserializer GetCacheInfo(ref string identity, string[]? col)
        {
            if (!TryGetQueryCache(identity, out QDeserializer? info))
            {
                info = new QDeserializer(identity, col);
                SetQueryCache(identity, info);
            }
            return info;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static string[] GetColumnW(ref DbDataReader dr, ref int cnt)
        {
            string[] colsnm = new string[cnt];
            //int[] ord = new int[cnt];

            for (int i = 0; i < cnt; i++)
            {
                colsnm[i] = dr.GetName(i);// cols.Rows[i]["ColumnName"].ToString();
            }
            return colsnm;
        }

        #endregion
        #region prop
        public string[] Columns { get; private set; } = [];
        private QObject[] _Rows =
          new QObject[1000];
        public QObject[] Rows => _Rows;
        int ColumnCount;
        int _size = 0;
        int _version = 0;
        #endregion
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static List<List<dynamic>> ExecMulti(DbConnection con, String sql)
        {
            var closed = con.State == System.Data.ConnectionState.Closed || con.State == System.Data.ConnectionState.Broken;

            if (closed) con.Open();
            var cmd = con.CreateCommand();// new IDbCommand(sql, con);
            cmd.CommandText = sql;cmd.CommandTimeout = 100000;
            var dr = cmd.ExecuteReader();
            var sqlArr = sql.Split(';');
            int ii = 0;
            List<List<Object>> lst = new List<List<Object>>(10);
            do
            {
                lst.Add(ReadData(dr, con.Database, sqlArr[ii++]));
            } while (dr.NextResult());
            dr.Close();
            return lst;
        }
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static List<object  > ReadData(DbDataReader dr, string db, string sql)
        {
            var arr = new List <Object>(500);
            int cnt = dr.FieldCount;
            string kk = $"{db.GetHashCode()}{sql.GetHashCode()}";
            var info = GetCacheInfo(ref kk, null, null);
            int indx = 0;
            if (info.Columns is null || info.FirstRFuncEx is null || info.Hash != kk)
            {
                if (dr.Read())
                {
                    info.FirstRFuncEx = QSerializer.GetFRowAsQobject();
                    var rt = info.FirstRFuncEx(dr);
                    info.Columns = rt.Item1;
                    SetQueryCache(kk, info);
                    arr.Add  (rt.Item2);
                }
                else
                    return new List<object>();
            }
            var cols = info.Columns;
            while (dr.Read())
            {
                var values = new object[cnt];
                dr.GetValues(values);
                
                arr.Add ( new QObject(values, cols));
            }
            return arr;

        }

        //static List<Object> ReadData(DbDataReader dr, string db, string sql)
        //{
        //    var arr = new QObject[500];
        //    int cnt = dr.FieldCount;
        //    string kk = $"{db.GetHashCode()}{sql.GetHashCode()}";
        //    var info = GetCacheInfo(ref kk, null, null);
        //    int indx = 0;
        //    if (info.Columns is null || info.FirstRFuncEx is null || info.Hash != kk)
        //    {
        //        if (dr.Read())
        //        {
        //            info.FirstRFuncEx = QSerializer.GetFRowAsQobject();
        //            var rt = info.FirstRFuncEx(dr);
        //            info.Columns = rt.Item1;
        //            SetQueryCache(kk, info);
        //            arr[indx++] = (rt.Item2);
        //        }
        //        else
        //            return new List<object>();
        //    }
        //    var cols = info.Columns;
        //    while (dr.Read())
        //    {
        //        var values = new object[cnt];
        //        dr.GetValues(values);
        //        if (arr.Length <= indx)
        //        {
        //            ResizeExternal(ref arr, arr.Length * 2);

        //        }

        //        arr[indx++] = new QObject(values, cols);
        //    }
        //    ResizeExternal(ref arr, indx);
        //    return new List<Object>(arr);

        //}
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
      
        [DebuggerHidden]
        static List<dynamic> ReadDataW(DbDataReader reader, Func<DbDataReader, dynamic> func, bool SingleRead = false)
        {
            List<dynamic> lst = new List<dynamic>();

            while (reader.Read())
            {
                lst.Add(func(reader));
                if (SingleRead) break;
            }
            return lst;

        }
        [DebuggerHidden]
        internal static DbCommand GetCmd(DbConnection con, string sql)
        {

            var cmd1 = con.CreateCommand();cmd1.CommandText = sql;cmd1.CommandTimeout = 100000;//. new OracleCommand(sql, con);
            if (cmd1 is OracleCommand cmd)
            {
                cmd.BindByName = true;
                cmd.RowsToFetchPerRoundTrip = 5000;
                cmd.InitialLONGFetchSize = 1024 * 1024 * 1024;
                cmd.InitialLOBFetchSize = 1024 * 1024 * 1024; ;
                cmd.FetchSize = 1024 * 1024 * 1024;
                return cmd;
            }
            return cmd1;
        }
        [DebuggerHidden]
        static string GetPrimary(DbConnection con, string tbl)
        {
            string sql = $@"
            SELECT
             kcu.COLUMN_NAME AS PrimaryKeyColumn
             FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
             JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
             ON tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
             WHERE tc.TABLE_NAME = '{tbl}'
             AND tc.CONSTRAINT_TYPE = 'PRIMARY KEY';";
            var cmd = GetCmd(con, sql);// new SqlCommand(sql, con);
            var dr = cmd.ExecuteReader();
            if (dr.Read())
                return dr["PrimaryKeyColumn"].ToString();
            else
                return null;
        }

        public static QObject GetSingleResult(DbConnection con, string sql)
        {
            var closed = con.State == System.Data.ConnectionState.Closed || con.State == System.Data.ConnectionState.Broken;
            if (closed) con.Open();
            var cmd = GetCmd(con, sql);// new SqlCommand(sql, con);
            cmd.CommandTimeout = 100000;
            DbDataReader dr = cmd.ExecuteReader();
            int cnt = dr.FieldCount;
            string kk = $"{con.Database}{sql.GetHashCode()}";
            var info =  GetCacheInfo(ref kk, QSerializer.GetRowAsQObject(), QSerializer.GetFRowAsQobject());
            var func = info.FuncEx;
            if (info.Columns is null || info.Hash != kk)
            {
                if (dr.Read())
                {
                    var rt = info.FirstRFuncEx(dr);
                    info.Columns = rt.Item1; ;
                    info.FirstRow = false;
                    SetQueryCache(kk, info);
                    return (rt.Item2);
                }
            }

            if (dr.Read())
            {
                var xx = new object[cnt];
                dr.GetValues(xx);
                var ret = new QObject(xx, info.Columns);
                dr.Close();
                return ret;
            }
            return null;
        }
        public static List<T> GetDataWithChild<T>(SqlConnection con, string sql, Type[] IncludeTypes)
        {
            var cmd = new SqlCommand(sql, con);
            cmd.CommandTimeout = 100000;
            var dr = cmd.ExecuteReader();
            int cnt = dr.FieldCount;
            List<T> fathers = new List<T>();
            List<ChildProp> lstfunc = new List<ChildProp>(IncludeTypes.Length);
            var func1 = QSerializer.GetObjDeserializer(dr, typeof(T));
            string key = GetPrimary(con, typeof(T).Name);
            Dictionary<long, T> fathersDict = new Dictionary<long, T>();

            for (int i = 0; i < IncludeTypes.Length; i++)
            {
                string kk = $"{con.Database}{sql.GetHashCode()}{IncludeTypes[i].Name}";
                var info = GetCacheInfo(ref kk, null, null);
                if (info.childProps is null || info.childProps.Count != IncludeTypes.Length)
                {
                    var prp = IncludeTypes[i].GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    var cl = prp.Select(a => a.Name).ToArray();
                    var chld = new ChildProp
                    {
                        Method = typeof(T).GetProperty(IncludeTypes[i].Name).PropertyType.GetMethod("Add"),
                        Property = typeof(T).GetProperty(IncludeTypes[i].Name),
                        Func = QSerializer.GetObjDeserializer(dr, IncludeTypes[i]),
                        Key = key,
                        classInfo = new ClassInfo(cl, prp, prp.Select(a => a.GetSetMethod()).ToArray())
                    };

                    lstfunc.Add(chld);
                    SetQueryCache(kk, info);
                }
                else lstfunc.Add(info.childProps[i]);
            }

            while (dr.Read())
            {


                var father = (T)func1(dr);
                long Key = (long)(father._getProp(key));
                for (int i = 0; i < IncludeTypes.Length; i++)
                {

                    var child = lstfunc[i].Func(dr);

                    if (!fathersDict.TryGetValue(Key, out var existingFather))
                    {
                        existingFather = father;
                        fathersDict[Key] = existingFather;
                        fathers.Add(existingFather);
                    }
                    if (lstfunc[i].Property != null)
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

            return fathers;
        }

        public static List<T> GetData<T>(OracleConnection con, string sql)
        {
            var closed = con.State == System.Data.ConnectionState.Closed || con.State == System.Data.ConnectionState.Broken;
            if (closed) con.Open();
            var __lst = new List<T>();
            var cmd = new OracleCommand(sql, con);
            cmd.CommandTimeout = 100000;
            DbDataReader dr = cmd.ExecuteReader();
            int cnt = dr.FieldCount;
            string kk = $"{con.Database}{sql.GetHashCode()}";
            var info = QDataTable.GetCacheInfo(ref kk, QSerializer.GetTypeDeserializer<T>(dr), QSerializer.GetTypeDeserializer<T>(dr));
            var func = info.FirstRFuncEx;


            while (dr.Read())
            {
                var xx = new object[cnt];
                dr.GetValues(xx);
                __lst.Add(func(dr));

            }
            dr.Close();
            return __lst;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void InitCmd(OracleCommand cmd)
        {
            cmd.FetchSize = 1024*1024*1024;
            cmd.RowsToFetchPerRoundTrip = 5000;
            cmd.InitialLOBFetchSize = 1024 * 1024 * 1024;
            cmd.InitialLONGFetchSize = 1024 * 1024 * 1024;

        }
        public static List<List<object>> GetMulQueryW(OracleConnection con, string sql)
        {
            var closed = con.State == System.Data.ConnectionState.Closed || con.State == System.Data.ConnectionState.Broken;
            if (closed) con.Open();
            RefCursorBuilder b;
            OracleCommand cmd;
            string kk = $"{con.Database}{sql.GetHashCode()}";
            var info = GetCacheInfo(ref kk, null, null);
            OracleDataReader dr;
            if (info.CursorBuilder is null || info.Hash != kk)
            {
                b = new RefCursorBuilder(sql);
                cmd = new OracleCommand(b.ToString(), con); InitCmd(cmd);
                dr = b.GetReader (cmd);
                b.func = RefCursorBuilder.GetDataSet();
                info.CursorBuilder = b;
                SetQueryCache(kk, info);
            }
            else
            {
                b = info.CursorBuilder;
                cmd = new OracleCommand(b.sql, con);
                InitCmd(cmd);
                dr = b.GetReaderW(cmd);
                //return b.func(b.GetCursor(), b.Count);

            }
            int indx = 0;
              List<List<object >>lst=new List<List<object>> (b.Count );
            do
            {
                lst.Add(ReadData (dr, con.Database,  $"{sql}{++indx}"));
            } while (dr.NextResult());
            dr.Close();
            return lst;

        }
        public static List<List<object>> GetMulQueryW(OracleConnection con, string sql,Type[] types)
        {
            var closed = con.State == System.Data.ConnectionState.Closed || con.State == System.Data.ConnectionState.Broken;
            if (closed) con.Open();
            RefCursorBuilder b;
            OracleCommand cmd;
            string kk = $"{con.Database}{sql.GetHashCode()}";
            var info = GetCacheInfo(ref kk, null, null);
            OracleDataReader dr;
            if (info.CursorBuilder is null || info.Hash != kk)
            {
                b = new RefCursorBuilder(sql);
                cmd = new OracleCommand(b.ToString(), con); InitCmd(cmd);
                dr = b.GetReader(cmd);
                info.CursorBuilder = b;
                SetQueryCache(kk, info);
            }
            else
            {
                b = info.CursorBuilder;
                cmd = new OracleCommand(b.sql, con);
                InitCmd(cmd);
                dr = b.GetReaderW(cmd);

            }
            int indx = 0;
            List<List<object>> lst = new List<List<object>>(b.Count);
            do
            {
                lst.Add(GetQuery (dr,types[indx],  $"{con.DatabaseName}{sql}{indx++}"));
            } while (dr.NextResult());
            dr.Close();
            return lst;
       

        }

        public static DataTable []  GetMulQuery(OracleConnection con, string sql)
        {
            var closed = con.State == System.Data.ConnectionState.Closed || con.State == System.Data.ConnectionState.Broken;
            if (closed) con.Open();
            RefCursorBuilder b;
            OracleCommand cmd; 
            string kk = $"{con.Database}{sql.GetHashCode()}";
            var info = GetCacheInfo(ref kk, null, null);
            if (info.CursorBuilder is null ||info.CursorBuilder.func==null || info.Hash != kk)
            {
                b = new RefCursorBuilder(sql);
                cmd= new OracleCommand(b.ToString(), con); InitCmd(cmd);
                b.RefCursors  = b.GetRefCursors(cmd);
                b.func = RefCursorBuilder.GetDataSet();
                info.CursorBuilder = b;
                SetQueryCache(kk, info);
            }
            else
            {
                b = info.CursorBuilder;
                cmd = new OracleCommand(b.sql, con);
                InitCmd(cmd);
                var x = b.AddParams(cmd);
                return b.func(b.GetCursor(),b.Count );
                
            }

            return b.func(b.RefCursors,b.Count);
            
        }

        public static List<T> GetQuery<T>(OracleConnection con, string sql)
        {
            var closed = con.State == System.Data.ConnectionState.Closed || con.State == System.Data.ConnectionState.Broken;
            if (closed) con.Open();
            var __lst = new List<T>();
            var cmd = new OracleCommand(sql, con);InitCmd(cmd);
            OracleDataReader dr = cmd.ExecuteReader();
            int cnt = dr.FieldCount;
            string[] cols = new string[cnt];

            string kk = $"{con.Database}{sql.GetHashCode()}";
            var info = GetCacheInfo(ref kk, null, null);
            if (info.props is null || info.Methods == null || info.Columns == null || info.Hash != kk)
            {
                var prp = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                var pp = prp.Select(a => a.Name).ToArray();
                string[] pppp = new string[cnt];
                var infooo = new PropertyInfo[cnt];
                var mttt = new MethodInfo[cnt];
                for (int i = 0; i < cnt; i++)
                {
                    cols[i] = dr.GetName(i);
                    int indx = Array.IndexOf(pp, cols[i]);
                    mttt[i] = prp[indx].GetSetMethod();
                    infooo[i] = prp[indx];

                }
                info.props = infooo;
                info.Columns = cols;
                info.Methods = mttt;
                info.FirstRFuncEx  = QSerializer.GetTypeDeserializerW<T>(dr, cols, infooo, mttt);
                SetQueryCache(kk, info);
            }


            var func = info.FirstRFuncEx;

            while (dr.Read())
            {
                object? Val = func(dr); 
                __lst.Add((T)Val );

            }
            dr.Close();
            return __lst;
        }

        public static List<object > GetQuery(OracleDataReader dr,Type type ,string sql)
        {
            
            int cnt = dr.FieldCount;
            string[] cols = new string[cnt];
            var __lst = new List<object>(500);
            string kk = $"{sql.GetHashCode()}";
            var info = GetCacheInfo(ref kk, null, null);
            if ( info.Columns == null || info.Hash != kk)
            {
                 
                for (int i = 0; i < cnt; i++)
                {
                    cols[i] = dr.GetName(i);
                }
                 
                info.Columns = cols;
                 
                info.FirstRFuncEx = QSerializer.GetTypeDeserializerW(dr, cols, type );
                SetQueryCache(kk, info);
            }


            var func = info.FirstRFuncEx;

            while (dr.Read())
            {
                object? Val = func(dr);
                __lst.Add(Val);

            }
     
            return __lst;
        }
       [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Load(OracleDataReader reader, string Hashcode)
        {
            _size = 0;

            int fieldCount = reader.FieldCount;
            ColumnCount = fieldCount;
            Columns = new string[fieldCount];
            Array.Clear(Rows, 0, Rows.Length);//.Clear();
            string kk = $"{Hashcode.GetHashCode()}";
            var info = QDataTable.GetCacheInfo(ref kk, null, null);// QTools.DataHelper.QSerializer.GetRowAsQObject(), QTools.DataHelper.QSerializer.GetFRowAsQobject());
            int indx = 0;
            if (info.Columns is null || info.FirstRFuncEx is null || info.Hash != kk)
            {
                if (reader.Read())
                {
                    info.FirstRFuncEx = QSerializer.GetFRowAsQobject();
                    var rt = info.FirstRFuncEx(reader);
                    info.Columns = rt.Item1;
                    Columns = rt.Item1;
                    SetQueryCache(kk, info);
                    Rows[indx++] = rt.Item2;
                }
                else return;
            }

            while (reader.Read())
            {
                object[] values = new object[fieldCount];
                reader.GetValues(values);

                if (_Rows.Length <= indx)
                {
                    Resize(_Rows.Length * 2);
                }

                _Rows[indx++] = new QObject(values, info.Columns);
            }

            Resize(indx);
            indx = 0;
            reader.Close();
        }

        public static List<QObject> LoadW(ref DbDataReader reader, string Hashcode)
        {
            QObject[] arr = new QObject[500];
            List<QObject> lst = new List<QObject>(2000);
            int _sz = 500;
            int fieldCount = reader.FieldCount;

            string kk = $"{Hashcode.GetHashCode()}";
            var info = QDataTable.GetCacheInfo(ref kk, QSerializer.GetRowAsQObject(), QSerializer.GetFRowAsQobject());
            var func = info.FuncEx;
            if (info.Columns is null || info.Hash != kk)
            {
                reader.Read();
                var rt = info.FirstRFuncEx(reader);
                info.Columns = rt.Item1;
                SetQueryCache(kk, info);
                arr[0] = (rt.Item2);
            }
            int indx = 1;

            while (reader.Read())
            {
                object[] values = new object[fieldCount];

                reader.GetValues(values);
                if (indx == _sz)
                {
                    lst.AddRange(arr);
                    Array.Clear(arr, 0, arr.Length);
                    indx = 0;
                }
                arr[indx++] = new QObject(values, info.Columns);


            }
            QObject[] xr = new QObject[indx];
            Array.Copy(arr, xr, indx);
            indx = 0;
            lst.AddRange(xr);
            reader.Close();
            return lst;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static  List<QObject > LoadWX(DbDataReader dr, string Hashcode)
        {
            var arr = new List<QObject >(5000);// QObject[1000];
            int cnt = dr.FieldCount;
            string kk = $"{Hashcode.GetHashCode()}";
            var info = GetCacheInfo(ref kk, null, null);
            int indx = 0;
            if (info.Columns is null || info.FirstRFuncEx is null || info.Hash != kk)
            {
                dr.Read();
                info.FirstRFuncEx = QSerializer.GetFRowAsQobject();
                var rt = info.FirstRFuncEx(dr);
                info.Columns = rt.Item1;
                SetQueryCache(kk, info);
                arr.Add( rt.Item2);
            }
            var cols = info.Columns;

            while (dr.Read())
            {
                //var values = new object[cnt];
                //dr.GetValues(values);
                //if (arr.Length <= indx)
                //{
                //    ResizeExternal(ref arr, arr.Length * 2);

                //}
                //QSerializer.GetObArr (dr,cnt)
                arr.Add(new QObject (QSerializer.GetObArr(dr, cnt), cols));// [indx++] = new QObject(values, cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);
                AddList(ref dr, ref arr, ref cnt, ref cols);

            }
            dr.Close();
            //ResizeExternal(ref arr, indx);
            return arr;// new List<QObject>(arr);// <ObjHelper >();
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
      static   void AddList(ref DbDataReader dr,ref List<QObject> arr,ref int cnt,ref string[]cols)
        {
            if(dr.Read ())
            arr.Add(new QObject(QSerializer.GetObArr(dr, cnt), cols));// [indx++] = new QObject(values, cols);

        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static List<dynamic> LoadWXR(DbDataReader dr, string Hashcode)
        {
            QObject[] arr;//= new QObject[1000];

            int cnt = dr.FieldCount;
            string kk = $"{Hashcode.GetHashCode()}";
            var info = GetCacheInfo(ref kk, null, null);
            int indx = 0;
            if (info.CreateIns is null || info.Columns is null || info.FirstRFuncEx is null || info.Hash != kk)
            {
                if (dr.Read())
                {
                    info.FirstRFuncEx = QSerializer.GetFRowAsQobject();
                    info.CreateArr = QSerializer.CreateArr<object>();
                    info.CreateIns = QSerializer.CreateIns();
                    info.BufferSize = 1000;
                    arr = new QObject[info.BufferSize];
                    var rt = info.FirstRFuncEx(dr);
                    info.Columns = rt.Item1;
                    SetQueryCache(kk, info);
                    arr[indx++] = (rt.Item2);
                }else return new List<dynamic> {   };
            }
            else
                arr = new QObject[info.BufferSize];

            var cols = info.Columns;
            while (dr.Read())
            {
                var values = new object[cnt];
                dr.GetValues(values);

                if (arr.Length <= indx)
                {
                    int sz = arr.Length * 2;
                    ResizeExternal(ref arr, sz);
                }


                arr[indx++] = info.CreateIns(values, cols);

            }
            dr.Close();
            ResizeExternal(ref arr, indx);
            if (indx != info.BufferSize || info.BufferSize == 1000)
            {
                info.BufferSize = indx;
                SetQueryCache(kk, info);
            }
            return new List<dynamic>(arr);//.ToList ();
        }


        //[MethodImpl(MethodImplOptions.AggressiveInlining)]
        //public static dynamic LoadWXORA(DbDataReader dr, string Hashcode)
        //{
        //    QObject[] arr;//= new QObject[1000];
        //    int cnt = dr.FieldCount;
        //    string kk = $"{Hashcode.GetHashCode()}";
        //    var info = GetCacheInfo(ref kk, null, null);
        //    int indx = 0;
        //    if (info.CreateIns is null || info.Columns is null || info.FirstRFuncExOra is null || info.Hash != kk)
        //    {
        //        if (dr.Read())
        //        {
        //            info.FirstRFuncExOra = QSerializer.GetFRowAsQobjectOra();
        //            info.CreateArr = QSerializer.CreateArr<object>();
        //            info.CreateIns = QSerializer.CreateIns();
        //            info.BufferSize = 1000;
        //            arr = new QObject[info.BufferSize];
        //            var rt = info.FirstRFuncExOra(dr);
        //            info.Columns = rt.Item1;
        //            SetQueryCache(kk, info);
        //            arr[indx++] = (rt.Item2);
        //        }
        //        else return new List<dynamic>();
        //    }
        //    else
        //        arr = new QObject[info.BufferSize];

        //    var cols = info.Columns;
             
        //    while (dr.Read())
        //    {
        //        var values =  new object[cnt];
        //        dr.GetValues(values);

        //        if (arr.Length <= indx)
        //        {
        //            int sz = arr.Length * 2;
        //            ResizeExternal(ref arr, sz);
        //        }


        //        arr[indx++] = info.CreateIns(values, cols);

        //    }

        //    ResizeExternal(ref arr, indx);
        //    if (indx != info.BufferSize || info.BufferSize == 1000)
        //    {
        //        info.BufferSize = indx;
        //        SetQueryCache(kk, info);
        //    }
        //    dr.Dispose();
        //    dr = null;
            
        //    return (arr); 
        //}

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static object[] GetObj(DbDataReader dr, int cnt, object[] values)
        {
            Array.Clear(values, 0, values.Length);
            //var values = new object[cnt];
            dr.GetValues(values);
            return values;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static object[] GetObj(DbDataReader dr, int cnt, Func<int, object[]> fn)
        {
            var values = fn(cnt);// new object[cnt];
            dr.GetValues(values);
            return values;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe object[] Clear(object[] ar)
        {
            object value = null;
            byte value2 = Unsafe.As<object, byte>(ref value);
            fixed (Object* ptr = ar)
                Unsafe.InitBlockUnaligned(ptr, value2, (uint)(ar.Length * IntPtr.Size));
            return ar;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe void Clear(ref QObject[] ar)
        {
            QObject value = null;
            byte value2 = Unsafe.As<QObject, byte>(ref value);
            fixed (QObject* ptr = ar)
                Unsafe.InitBlockUnaligned(ptr, value2, (uint)(ar.Length * IntPtr.Size));

        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void AddRangeEx(QObject[] array, ref QObject[] dst, int len, int indx)
        {
            int cnt = len + indx;
            if ((uint)dst.Length != (uint)cnt)
                ResizeExternal(ref dst, cnt);
            AddEx(array, ref dst, len, indx);
            len += indx;

        }
        public int Count => _size;
        internal void AddRange(QObject[] array, int indx)
        {
            int cnt = _size + indx;
            if ((uint)Rows.Length != (uint)cnt)
                Resize(cnt);
            Add(array, indx);
            _size += indx;
        }
              [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal  static unsafe void AddEx(QObject[] array, ref QObject[] dst, int indx, int len)
        {
            fixed (QObject* ptr = &dst[indx])
            fixed (QObject* ptr2 = array)
                Unsafe.CopyBlock(ptr, ptr2, (uint)(len * IntPtr.Size));

        }
        internal unsafe void Add(QObject[] array, int len)
        {
            fixed (QObject* ptr = &Rows[_size])
            fixed (QObject* ptr2 = array)
                Unsafe.CopyBlock(ptr, ptr2, (uint)(len * IntPtr.Size));

        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal unsafe void Add(QObject[] array)
        {
            fixed (QObject* ptr = &Rows[_size])
            fixed (QObject* ptr2 = array)
                Buffer.MemoryCopy(ptr2, ptr, Rows.Length * IntPtr.Size, array.Length * IntPtr.Size);

        }
        internal unsafe void __Resize(int newsize)
        {
            QObject[] array = new QObject[newsize];
            int sz = Rows.Length > newsize ? newsize : Rows.Length;
            fixed (QObject* ptr = Rows)
            fixed (QObject* ptr2 = array)
                Buffer.MemoryCopy(ptr, ptr2, array.Length * IntPtr.Size, sz * IntPtr.Size);
            _Rows = array;

        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal unsafe void Resize(int NewSize)
        {
            //IntPtr pt=(IntPtr ) Unsafe.AsPointer(ref Rows[0]);
            QObject[] array = new QObject[NewSize];
            int sz = Rows.Length > NewSize ? NewSize : Rows.Length;
            fixed (QObject* ptr = Rows)
            fixed (QObject* ptr2 = array)
            {
                Unsafe.CopyBlock(ptr2, ptr, (uint)(sz * IntPtr.Size));

            }
            _Rows = array;

        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe void ResizeExternalAndCopy(ref QObject[] Arr, QObject[] Arr2, int NewSize, int indx, int len)
        {

            QObject[] array = new QObject[NewSize];
            fixed (QObject* ptr = Arr)
            fixed (QObject* ptr2 = array)
            fixed (QObject* ptr3 = &array[indx])
            fixed (QObject* ptr4 = Arr2)
            {
                Unsafe.CopyBlock(ptr2, ptr, (uint)(Arr.Length * IntPtr.Size));
                Unsafe.CopyBlock(ptr3, ptr4, (uint)(len * IntPtr.Size));
            }
            Arr = array;



        }
        static readonly object lck = new object();
        [MethodImpl(MethodImplOptions.AggressiveInlining)]


        internal static unsafe void ResizeExternal(ref QObject[] Arr, int NewSize)
        {

            QObject[] array = new QObject[NewSize];
            int sz = Arr.Length > NewSize ? NewSize : Arr.Length;
            fixed (QObject* ptr = Arr)
            fixed (QObject* ptr2 = array)
            {
                Unsafe.CopyBlock(ptr2, ptr, (uint)(sz * IntPtr.Size));

            }
            Arr = array;
            //return array;


        }
        internal static unsafe ObjHelper[] ResizeExternalW(ObjHelper[] Arr, int NewSize)
        {
            ObjHelper[] array = new ObjHelper[NewSize];
            int sz = Arr.Length > NewSize ? NewSize : Arr.Length;
            int x = Unsafe.SizeOf<ObjHelper>();
            fixed (ObjHelper* ptr = Arr)
            fixed (ObjHelper* ptr2 = array)
            {
                Unsafe.CopyBlock(ptr2, ptr, (uint)(sz * x));

            }
            return array;

        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe void CopyTo(Object[] src, Object[] dstArr)
        {
            if (dstArr == null || dstArr.Length == 0)
                throw new ArgumentNullException("array is null");

            fixed (Object* ptr = src)
            fixed (Object* ptr2 = dstArr)
            {
                Unsafe.CopyBlock(ptr2, ptr, (uint)(src.Length * IntPtr.Size));

            }
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe void CopyTo(Object[] src, Object[] dstArr, int ln)
        {
            if (dstArr == null || dstArr.Length == 0)
                throw new ArgumentNullException("array is null");

            fixed (Object* ptr = src)
            fixed (Object* ptr2 = dstArr)
            {
                Unsafe.CopyBlock(ptr2, ptr, (uint)(ln * IntPtr.Size));

            }
        }
        internal unsafe void CopyTo(QObject[] dstArr)
        {
            if (dstArr == null || dstArr.Length == 0)
                throw new ArgumentNullException("array is null");

            fixed (QObject* ptr = Rows)
            fixed (QObject* ptr2 = dstArr)
            {
                Unsafe.CopyBlock(ptr2, ptr, (uint)(Rows.Length * IntPtr.Size));

            }
        }
        internal void _Resize(int newSize)
        {
            QObject[] array = new QObject[newSize];
            if (_size > 0)
            {
                Array.Copy(Rows, 0, array, 0, _size);
            }
            _Rows = array;
        }
        public Enumerator GetEnumerator()
        {
            return new Enumerator(this);
        }
        IEnumerator IEnumerable.GetEnumerator()
        {
            return new Enumerator(this);
        }

        IEnumerator<QObject> IEnumerable<QObject>.GetEnumerator()
        {
            return new Enumerator(this);
        }

        public struct Enumerator : IEnumerator<QObject>, IDisposable, IEnumerator
        {
            private QDataTable list;

            private int index;

            private int version;

            private QObject current;

            public QObject Current
            {

                get
                {
                    return current;
                }
            }

            object IEnumerator.Current
            {

                get
                {
                    if (index == 0 || index == list._size + 1)
                    {
                        throw new InvalidOperationException("");
                    }

                    return Current;
                }
            }

            internal Enumerator(QDataTable list)
            {
                this.list = list;
                index = 0;
                version = list._version;
                current = default(QObject);
            }

            public void Dispose()
            {
            }

            public bool MoveNext()
            {
                QDataTable list = this.list;
                if (version == list._version && (uint)index < (uint)list._size)
                {
                    current = list.Rows[index];
                    index++;
                    return true;
                }

                return MoveNextRare();
            }

            private bool MoveNextRare()
            {
                if (version != list._version)
                {
                }

                index = list._size + 1;
                current = default(QObject);
                return false;
            }


            void IEnumerator.Reset()
            {
                if (version != list._version)
                {
                    ////ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_EnumFailedVersion);
                }

                index = 0;
                current = default(QObject);
            }
        }


    }
    #endregion
}
