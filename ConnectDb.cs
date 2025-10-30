using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;
using Org.BouncyCastle.Utilities.Collections;
using Qsm.QTools.Oracle.Dynamic;
using Qsm.QTools.Oracle.Mapper;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
namespace Qsm.QTools.Oracle
{
    public class ConnectDb : IDisposable
    {
        internal string constr;
        internal OracleConnection con;
        #region ctors
        public ConnectDb()
        {
            con = new OracleConnection(ConfigurationManager.ConnectionStrings["ORA"].ConnectionString);
            con.FetchSize = (1024 * 1024 * 1024);
            con.RowsToFetchPerRoundTrip = 10000;
            con.BindByName = true;
        }
        public ConnectDb(string connectionString)
        {
            con = new OracleConnection(connectionString);
            con.FetchSize = (1024 * 1024 * 1024);
            con.RowsToFetchPerRoundTrip = 10000;
            con.BindByName = true;
        }
        public ConnectDb(string usr, string pwd)
        {
            con = new OracleConnection(ConfigurationManager.ConnectionStrings["ORA"].ConnectionString.Replace("SAL_2019_1", usr).Replace("db", pwd));
            con.FetchSize = (1024 * 1024 * 1024);
            con.RowsToFetchPerRoundTrip = 10000;
            con.BindByName = true;
        }
        #endregion
        public void Open()
        {
            if (con != null)
            {
                var statte = con.State == System.Data.ConnectionState.Closed || con.State == System.Data.ConnectionState.Broken;
                if (statte) con.Open();
            }
        }
        public void Close()
        {
            con.Close();
        }

        public void Dispose()
        {

        }
        public void ExecSql(string sql)
        {
            //ALTER SESSION ENABLE PARALLEL DML;
            //INSERT /*+ PARALLEL(target, 4) APPEND */// INTO targetSELECT* FROM source;
            var TRZ = con.BeginTransaction();
            var cmd = CreateCmd(sql);
            cmd.Transaction = TRZ;
            try
            {
                cmd.ExecuteNonQuery();
                TRZ.Commit();
            }
            catch
            {
                TRZ.Rollback();
            }
        }
        public List<dynamic> GetData(string sql)
        {
            dynamic rt = con.GetDirectData<QObject>(sql);
            return rt;
        }
        public List<T> GetData<T>(string sql)
        {
            return con.GetDirectData<T>(sql);
        }
        public List<dynamic> GetQueryResult(string sql, long Buffer)
        {
            string hash = $"{$"{sql}{con.DatabaseName}"}";
            return QDataTable.LoadWXR(GetDataReader(sql, Buffer), hash);
        }
        string str = "begin ", endstr = "end;";
        public string buildCursor(string curName, string selectQuery)
        {

            return $"open :{curName} for {selectQuery};";
        }
        public object  GetMultiQueryResult(string sql, Type[]types)
        { 
            return QDataTable.GetMulQueryW (con,sql,types );
            
        }
        public object  GetMultiQueryResultW(string sql) 
        {
            return QDataTable.GetMulQueryW(con, sql);
             
        }
        public DataTable [] GetMultiQueryResult(string sql) 
        {
            return QDataTable.GetMulQuery(con, sql);
 
        }

        public OracleRefCursor[] GetRefCursors(OracleCommand cmd, int count)
        {

            OracleParameter[] PR = new OracleParameter[count];
            for (int i = 0; i < count; i++)
            {
                PR[i] = cmd.Parameters.Add($"C{i + 1}",
                  OracleDbType.RefCursor, ParameterDirection.Output);
            }
            try
            {
                cmd.ExecuteNonQuery();
            }
            catch (Exception e)
            {
                Console.WriteLine("Error: {0}", e.Message);
            }

            OracleRefCursor[] refCursors = new OracleRefCursor[count];
            for (int i = 0; i < count; i++)
                refCursors[i] = (OracleRefCursor)PR[i].Value;

            return refCursors;
        }
        public List<dynamic> GetQueryResult(string sql)
        {
            string hash = $"{$"{sql}{con.DatabaseName}"}";
            return QDataTable.LoadWXR(GetDataReader(sql), hash);
        }
        public QDataTable GetQDataTable(string sql)
        {
            var tbl = new QDataTable();
            string hash = $"{$"{sql}{con.DatabaseName}"}";
            tbl.Load(GetDataReader(sql), hash);
            return tbl;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public List<T> GetTypedListOf<T>(string sql)
        {
            return QDataTable.GetQuery<T>(con, sql);// con.GetDirectData<QObject>(sql);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T GetSingleRow<T>(string sql)
        {
            return con.GetSingleRow<T>(sql);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public dynamic GetSingleResult(string sql)
        {
            return QDataTable.GetSingleResult(con, sql);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public object GetFieldValue(string sql, string fldName)
        {
            var dr = GetDataReader(sql);
            if (dr != null && dr.Read())
            {
                return dr[fldName];
            }
            return null;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]

        public bool IsFound(string sql)
        {
            return CreateCmd(sql).ExecuteReader().HasRows;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]

        public ICollection<List<dynamic>> ExecMulti(string sql)
        {
            return QDataTable.ExecMulti(con, sql);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]

        public IEnumerable<T> GetDataAsEnumerable<T>(string sql)
        {
            return con.GetDirectDataW<T>(sql);
        }
        public IEnumerable<dynamic> GetQueryEnumerable(string sql)
        {
            return con.GetDirectDataW<QObject>(sql);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DataTable GetDataTable(string sql)
        {
            OracleDataAdapter adr = new OracleDataAdapter(CreateCmd(sql));
            DataTable tbl = new DataTable();
            adr.Fill(tbl);
            return tbl;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public OracleDataReader GetDataReader(string sql, long BufferSize = 5000)
        {
            var dr = CreateCmd(sql).ExecuteReader();
            dr.RowsToFetchPerRoundTrip = BufferSize;// dr.RowSize * 2000;
            dr.FetchSize = dr.RowSize * BufferSize;// 1024*1024;.ExecuteReader();
            return dr;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public OracleDataAdapter GetDataAdapter(string sql) => new OracleDataAdapter(CreateCmd(sql));
        internal OracleConnection GetCon()
        {

            var conn = new OracleConnection();
            conn.ConnectionString = ConfigurationManager.ConnectionStrings["ORA"].ConnectionString;
            con.FetchSize = (1024 * 1024 * 1024);
            con.RowsToFetchPerRoundTrip = 5000;
            con.BindByName = true;
            conn.Open();
            return conn;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal OracleCommand CreateCmd(string sql, long BufferSize = 5000)
        {
            var cmd = new OracleCommand(sql, con);
            cmd.BindByName = true;
            cmd.RowsToFetchPerRoundTrip = BufferSize;
            cmd.InitialLONGFetchSize = 1024 * 1024 * 1024;
            cmd.InitialLOBFetchSize = 1024 * 1024 * 1024; ;
            cmd.FetchSize = 1024 * 1024 * 1024;
            return cmd;
        }
        public OracleConnection GetConnection
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]

            get
            {
                return con;
            }
        }
    }
    internal class RefCursorBuilder
    {
        StringBuilder sb = new StringBuilder("begin ");
        int hashcode;
        int count;
        public  string sql;
        OracleParameter[] oraparams;
        public OracleRefCursor[] RefCursors { get; set; }
        public  Func<OracleRefCursor[],  int, DataTable[]> func;
        public int Count => count;
        public   static Func<OracleRefCursor[], DataSet> GetDataSet1()
            {
            return (OracleRefCursor[] refCursors) =>
            {
                OracleDataAdapter da = new OracleDataAdapter();
                DataSet ds = new DataSet();
                for (int i = 0; i < refCursors.Length; i++)
                {
                    DataTable T = new DataTable();
                    da.Fill(T, refCursors[i]);
                    ds.Tables.Add(T);
                }
                return ds;
            };
           }
        public static Func<OracleRefCursor[],int  , DataTable[]> GetDataSet()
        {
            return (OracleRefCursor[] refCursors,int cnt) =>
            {
                OracleDataAdapter da = new OracleDataAdapter();
                DataTable [] ds = new DataTable [cnt];
                for (int i = 0; i < refCursors.Length; i++)
                {
                    ds[i] = new DataTable();
                    da.Fill(ds[i], refCursors[i]);
                                    
                }
                return ds;
            };
        }
        public RefCursorBuilder() { }

        public RefCursorBuilder(string s)
        {
            var ar = s.Split(';').Where (a=>!string.IsNullOrEmpty (a)).ToArray ();
            count = ar.Length;
            for (int i = 0; i < ar.Length; i++)
            {
                string item = ar[i];
                sb.Append(buildCursor($"C{i+1}", item));
            }
            sb.Append("end;");
            sql = sb.ToString();
            hashcode = sb.GetHashCode();
        }
        internal string buildCursor(string curName, string selectQuery)
        {

            return $"open :{curName} for {selectQuery};";
        }
        public override string ToString() { return  sb.ToString();
             }
        public override int GetHashCode()
        {
            return hashcode;
        }
        public bool  AddParams(OracleCommand cmd)
        {
            cmd.Parameters.AddRange(oraparams );//return cmd;
            try
            {
                cmd.ExecuteNonQuery();return true;
            }
            catch (Exception e)
            {
                Console.WriteLine("Error: {0}", e.Message);return false;
            }
        }
        public OracleDataReader  GetReaderW(OracleCommand cmd)
        {
            cmd.Parameters.AddRange(oraparams);//return cmd;
            try
            {
               var dr= cmd.ExecuteReader (); return dr;
            }
            catch (Exception e)
            {
                Console.WriteLine("Error: {0}", e.Message); return null ;
            }
        }
        public OracleDataReader GetReader(OracleCommand cmd)
        {

            oraparams = new OracleParameter[count];
            for (int i = 0; i < count; i++)
            {
                oraparams[i] = cmd.Parameters.Add($"C{i + 1}",
                OracleDbType.RefCursor, ParameterDirection.Output);
                oraparams[i].ArrayBindSize = new int[] { 5000 };
            }
            try
            {
                var dr = cmd.ExecuteReader();
                return dr;
                 
            }
            catch (Exception e)
            {
                Console.WriteLine("Error: {0}", e.Message);
            }

             

            return null ;
        }

        public OracleRefCursor[] GetRefCursors(OracleCommand cmd)
        {

            oraparams = new OracleParameter[count];
            for (int i = 0; i < count; i++)
            {
                  oraparams[i] = cmd.Parameters.Add($"C{i + 1}",
                  OracleDbType.RefCursor, ParameterDirection.Output);
                oraparams[i].ArrayBindSize = new int[] { 5000 };

                //oraparams[i].Value.
            }
            try
            {
               //var dr= cmd.ExecuteReader();
                cmd.ExecuteNonQuery();
            }
            catch (Exception e)
            {
                Console.WriteLine("Error: {0}", e.Message);
            }

              this.RefCursors = new OracleRefCursor[count];
            for (int i = 0; i < count; i++)
            {
                this.RefCursors[i] = (OracleRefCursor)oraparams[i].Value;
                this.RefCursors[i].FetchSize = 1024 * 1024;// * 1024;
                this.RefCursors[i].RowsToFetchPerRoundTrip = 5000;
            }

            return RefCursors;
        }
        public OracleRefCursor[] GetCursor()
        {
            this.RefCursors = new OracleRefCursor[count];
            for (int i = 0; i < count; i++)
            {
                this.RefCursors[i] = (OracleRefCursor)oraparams[i].Value;
                this.RefCursors[i].FetchSize = 1024 * 1024;// * 1024;
                this.RefCursors[i].RowsToFetchPerRoundTrip = 5000;
            }

            return RefCursors;
        }
    }
}
