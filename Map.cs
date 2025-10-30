using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Qsm.QTools.Oracle.Mapper
{
    using Qsm.QTools.Oracle.Dynamic;
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Data;
    using System.Data.Common;
    using System.Data.SqlClient;
    using System.Linq;
    using System.Linq.Expressions;
    using System.Reflection;
    using System.Reflection.Emit;
    using System.Runtime.CompilerServices;
    #region someBuilder
    public static class DataReaderMapper
    {
        // Cache: key = "Type|col1,col2,...", value = compiled delegate
        private static readonly ConcurrentDictionary<string, Func<DbDataReader, object>> _cache
            = new ConcurrentDictionary<string, Func<DbDataReader, object>>(StringComparer.Ordinal);

        public static T MapTo<T>(DbDataReader reader, int hash, PropertyInfo[] props, string[] cols) where T : new()
        {
            string key = typeof(T).FullName + $"|{hash}";// + string.Join(",", cols);// Enumerable.Range(0, reader.FieldCount)
                                                                 //.Select(reader.GetName));
            var func = _cache.GetOrAdd(key, _ => BuildMapper<T>(reader,props ,cols ));
            return (T)func(reader);
        }

        public static Func<DbDataReader, object> BuildILMapper<T>(
            DbDataReader reader,
            PropertyInfo[] props,
            string[] cols, MethodInfo[] mth,
            ConstructorInfo[] ctors, Type[]targetTypes, bool[]isNullables
        ) where T : new()
        {
            // DynamicMethod(Func<DbDataReader, object>)
            var dm = new DynamicMethod(
                "BuildMapper_" + typeof(T).Name,
                typeof(object),
                new[] { typeof(DbDataReader)},
                typeof(DataReaderMapper).Module,
                true
            );

            ILGenerator il = dm.GetILGenerator();
            Type type = typeof(T);
            // Local 0: T result
            LocalBuilder result = il.DeclareLocal(type);// typeof(T));

            // result = new T()
            il.Emit(OpCodes.Newobj, type.GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, result);
            var GetVal = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetValue));
            var IsNull = typeof(DbDataReader).GetMethod(nameof(DbDataReader.IsDBNull));
            var fromHandle = typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle));
            var convert = typeof(Convert).GetMethod(nameof(Convert.ChangeType), new[] { typeof(object), typeof(Type) });
            for (int i = 0; i < reader.FieldCount; i++)
            {
                PropertyInfo prop = props[i];
                if (prop == null) continue;

                Type propType = prop.PropertyType;
                bool isNullable = isNullables[i];// propType.IsGenericType &&
                                  //propType.GetGenericTypeDefinition() == typeof(Nullable<>);
                Type targetType = targetTypes[i];// isNullable ? Nullable.GetUnderlyingType(propType) : propType;

                Label endIf = il.DefineLabel();

                // if (r.IsDBNull(i)) goto endIf
                il.Emit(OpCodes.Ldarg_0);                  // DbDataReader
                il.Emit(OpCodes.Ldc_I4, i);                // column index
                il.Emit(OpCodes.Callvirt,IsNull 
                   );
                il.Emit(OpCodes.Brtrue_S, endIf);

                // object value = r.GetValue(i)
                il.Emit(OpCodes.Ldloc, result);            // result
                il.Emit(OpCodes.Ldarg_0);                  // reader
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt,GetVal 
                    );

                // Convert.ChangeType(value, targetType)
                il.Emit(OpCodes.Ldtoken, targetType);
                il.Emit(OpCodes.Call,fromHandle );
                il.Emit(OpCodes.Call,convert );

                // cast to targetType
                if (targetType.IsValueType)
                {
                    il.Emit(OpCodes.Unbox_Any, targetType);
                }
                else
                {
                    il.Emit(OpCodes.Castclass, targetType);
                }

                // if Nullable<T>, wrap into Nullable<T>
                if (isNullable)
                {
                    ConstructorInfo ctor = ctors[i];// propType.GetConstructor(new[] { targetType });
                    il.Emit(OpCodes.Newobj, ctor);
                }

                // result.Prop = (propType)value
                MethodInfo setMethod = mth[i];// prop.GetSetMethod(true);
                il.Emit(OpCodes.Callvirt, setMethod);

                il.MarkLabel(endIf);
            }

            // return result
            il.Emit(OpCodes.Ldloc, result);
            if (type.IsValueType)
                il.Emit(OpCodes.Box, type); // box to object if T is struct
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, object>)dm.CreateDelegate(typeof(Func<DbDataReader,object>));
        }

   public static Func<DbDataReader, object> BuildMapperW<T>(
            DbDataReader reader,
            PropertyInfo[] props,
            string[] cols
        )  
        {
            // DynamicMethod(Func<DbDataReader, object>)
            var dm = new DynamicMethod(
                "BuildMapper_" + typeof(T).Name,
                typeof(object),
                new[] { typeof(DbDataReader) },
                typeof(DataReaderMapper ).Module,
                true
            );

            ILGenerator il = dm.GetILGenerator();

            // Local 0: T result
            LocalBuilder result = il.DeclareLocal(typeof(T));

            // result = new T()
            il.Emit(OpCodes.Newobj, typeof(T).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, result);

            for (int i = 0; i < reader.FieldCount; i++)
            {
                PropertyInfo prop = props[i];
                if (prop == null) continue;

                Type propType = prop.PropertyType;
                bool isNullable = propType.IsGenericType &&
                                  propType.GetGenericTypeDefinition() == typeof(Nullable<>);
                Type targetType = isNullable ? Nullable.GetUnderlyingType(propType) : propType;

                Label endIf = il.DefineLabel();

                // if (r.IsDBNull(i)) goto endIf
                il.Emit(OpCodes.Ldarg_0);                  // DbDataReader
                il.Emit(OpCodes.Ldc_I4, i);                // column index
                il.Emit(OpCodes.Callvirt,
                    typeof(DbDataReader).GetMethod(nameof(DbDataReader.IsDBNull)));
                il.Emit(OpCodes.Brtrue_S, endIf);

                // object value = r.GetValue(i)
                il.Emit(OpCodes.Ldloc, result);            // result
                il.Emit(OpCodes.Ldarg_0);                  // reader
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt,
                    typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetValue)));

                // Convert.ChangeType(value, targetType)
                il.Emit(OpCodes.Ldtoken, targetType);
                il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle)));
                il.Emit(OpCodes.Call,
                    typeof(Convert).GetMethod(nameof(Convert.ChangeType),
                        new[] { typeof(object), typeof(Type) }));

                // cast to targetType
                if (targetType.IsValueType)
                {
                    il.Emit(OpCodes.Unbox_Any, targetType);
                }
                else
                {
                    il.Emit(OpCodes.Castclass, targetType);
                }

                // if Nullable<T>, wrap into Nullable<T>
                if (isNullable)
                {
                    ConstructorInfo ctor = propType.GetConstructor(new[] { targetType });
                    il.Emit(OpCodes.Newobj, ctor);
                }

                // result.Prop = (propType)value
                MethodInfo setMethod = prop.GetSetMethod(true);
                il.Emit(OpCodes.Callvirt, setMethod);

                il.MarkLabel(endIf);
            }

            // return result
            il.Emit(OpCodes.Ldloc, result);
            if (typeof(T).IsValueType)
                il.Emit(OpCodes.Box, typeof(T)); // box to object if T is struct
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, object>)dm.CreateDelegate(typeof(Func<DbDataReader, object>));
        }


        /// <summary>
        /// Generates a DynamicMethod that reads all rows and returns List<T>.
        /// The generated method has the signature:
        ///   Func<DbDataReader, Func<DbDataReader,object>, List<T>>
        /// </summary>
        public static Func<DbDataReader, Func<DbDataReader, object>, List<T>>BuildReader<T>() //where T : new()
        {
            var dm = new DynamicMethod(
                "ReadAll_" + typeof(T).Name,
                typeof(List<T>),
                new[] { typeof(DbDataReader), typeof(Func<DbDataReader, object>) },
                typeof(DataReaderMapper).Module,
                true
            );

            ILGenerator il = dm.GetILGenerator();

            // locals
            LocalBuilder list = il.DeclareLocal(typeof(List<T>)); // 0

            // list = new List<T>()
            il.Emit(OpCodes.Newobj,
                typeof(List<T>).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, list);

            // while loop setup
            Label loopStart = il.DefineLabel();
            Label loopCheck = il.DefineLabel();

            il.Emit(OpCodes.Br_S, loopCheck);

            // ---------- loop body ----------
            il.MarkLabel(loopStart);

            // list.Add((T)func(dr))
            il.Emit(OpCodes.Ldloc, list);           // list
            il.Emit(OpCodes.Ldarg_1);               // func
            il.Emit(OpCodes.Ldarg_0);               // dr
            il.Emit(OpCodes.Callvirt,
                typeof(Func<DbDataReader, object>).GetMethod("Invoke"));
            if (typeof(T).IsValueType)
                il.Emit(OpCodes.Unbox_Any, typeof(T));
            else
                il.Emit(OpCodes.Castclass, typeof(T));
            il.Emit(OpCodes.Callvirt,
                typeof(List<T>).GetMethod("Add"));

            // ---------- loop check ----------
            il.MarkLabel(loopCheck);
            il.Emit(OpCodes.Ldarg_0); // dr
            il.Emit(OpCodes.Callvirt,
                typeof(DbDataReader).GetMethod("Read"));
            il.Emit(OpCodes.Brtrue_S, loopStart);

            // return list
            il.Emit(OpCodes.Ldloc, list);
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, Func<DbDataReader, object>, List<T>>)
                dm.CreateDelegate(typeof(Func<DbDataReader, Func<DbDataReader, object>, List<T>>));
        }


        public static Func<DbDataReader, object> BuildMapper<T>(DbDataReader reader, PropertyInfo[]_props,string[]cols)// where T : new()
        {
            var param = Expression.Parameter(typeof(DbDataReader), "r");
            var resultVar = Expression.Variable(typeof(T), "result");
            var expressions = new List<Expression>
        {
            Expression.Assign(resultVar, Expression.New(typeof(T)))
        };

            var props = _props;//  typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                                 //.Where(p => p.CanWrite);

            for (int i = 0; i < reader.FieldCount; i++)
            {
                string colName = cols[i];// reader.GetName(i);
                var prop = props[i];//.FirstOrDefault(p =>
                            //string.Equals(p.Name, colName, StringComparison.OrdinalIgnoreCase));
                if (prop == null) continue;

                // Determine target type (handle Nullable<T>)
                Type propType = prop.PropertyType;
                bool isNullable = propType.IsGenericType &&
                                  propType.GetGenericTypeDefinition() == typeof(Nullable<>);
                Type targetType = isNullable ? Nullable.GetUnderlyingType(propType) : propType;

                // r.IsDBNull(i)
                var isDbNull = Expression.Call(param, nameof(DbDataReader.IsDBNull), null,
                                               Expression.Constant(i));
                // r.GetValue(i)
                var getValue = Expression.Call(param, nameof(DbDataReader.GetValue), null,
                                               Expression.Constant(i));
                // Convert.ChangeType(r.GetValue(i), targetType)
                var changeType = Expression.Call(typeof(Convert), nameof(Convert.ChangeType), null,
                                                 getValue, Expression.Constant(targetType));
                // (targetType) Convert.ChangeType(...)
                var converted = Expression.Convert(changeType, targetType);

                // If property is Nullable<T>, wrap the converted value
                Expression finalValue = isNullable
                    ? Expression.Convert(converted, propType) // cast to Nullable<T>
                    : converted;

                // r.IsDBNull(i) ? default(propType) : finalValue
                var assign = Expression.Assign(
                    Expression.Property(resultVar, prop),
                    Expression.Condition(isDbNull,
                        Expression.Default(propType),
                        finalValue)
                );

                expressions.Add(assign);
            }

            expressions.Add(resultVar); // return result

            var body = Expression.Block(new[] { resultVar }, expressions);
            return Expression.Lambda<Func<DbDataReader, object>>(body, param).Compile();
        }
 
        public static Func<DbDataReader, string[], QObject> BuildMapper()
        {
           
            var readerParam = Expression.Parameter(typeof(DbDataReader), "r");
            var columnsParam = Expression.Parameter(typeof(string[]), "columns");

            // r.FieldCount
            var fieldCount = Expression.Property(readerParam, nameof(DbDataReader.FieldCount));

            
            var bufferVar = Expression.Variable(typeof(object[]), "buffer");
            var newArray = Expression.NewArrayBounds(typeof(object), fieldCount);
            var assignBuf = Expression.Assign(bufferVar, newArray);

      
            var callGetValues = Expression.Call(
                readerParam,
                nameof(DbDataReader.GetValues),
                typeArguments: null,
                bufferVar
            );

       
            var ctor = typeof(QObject).GetConstructor(new[] { typeof(object[]), typeof(string[]) });
            var newQobject = Expression.New(ctor, bufferVar, columnsParam);
 
            var block = Expression.Block(
                new[] { bufferVar },
                assignBuf,
                callGetValues,
                newQobject
            );

             
            return Expression.Lambda<Func<DbDataReader, string[], QObject>>(
                block,
                readerParam,
                columnsParam
            ).Compile();
        }
    

       public static Func<DbDataReader, string[], List<QObject>> BuildReader()
        {
            // Parameters: (DbDataReader r, string[] columns) =>
            var readerParam = Expression.Parameter(typeof(DbDataReader), "r");
            var columnsParam = Expression.Parameter(typeof(string[]), "columns");

            // Variables
            var listVar = Expression.Variable(typeof(List<QObject>), "list");
            var bufferVar = Expression.Variable(typeof(object[]), "buffer");

            // list = new List<Qobject>()
           // var ctorlst = typeof(List<QObject>).GetConstructor(new[] { typeof(int) });
            
            var listCtor = /*Expression.New(ctorlst, Expression.Constant(1000));/*/ Expression.New(typeof(List<QObject>));
            var assignList = Expression.Assign(listVar, listCtor);

            // r.FieldCount
            var fieldCount = Expression.Property(readerParam, nameof(DbDataReader.FieldCount));

            // buffer = new object[r.FieldCount]
            var newArray = Expression.NewArrayBounds(typeof(object), fieldCount);
            var assignBuffer = Expression.Assign(bufferVar, newArray);

            // r.GetValues(buffer)
            var callGetValues = Expression.Call(
                readerParam,
                nameof(DbDataReader.GetValues),
                typeArguments: null,
                bufferVar
            );

            // new Qobject(buffer, columns)
            var ctorQ = typeof(QObject).GetConstructor(new[] { typeof(object[]), typeof(string[]) });
            var newQobject = Expression.New(ctorQ, bufferVar, columnsParam);

            // list.Add(...)
            var callAdd = Expression.Call(
                listVar,
                typeof(List<QObject>).GetMethod(nameof(List<QObject>.Add)),
                newQobject
            );

            // Reader.Read()
            var callRead = Expression.Call(
                readerParam,
                nameof(DbDataReader.Read),
                typeArguments: null
            );

            // Loop:
            // while (r.Read()) {
            //     buffer = new object[r.FieldCount];
            //     r.GetValues(buffer);
            //     list.Add(new Qobject(buffer, columns));
            // }
            var breakLabel = Expression.Label("LoopBreak");
            var loop = Expression.Loop(
                Expression.IfThenElse(
                    callRead,
                    Expression.Block(assignBuffer, callGetValues, callAdd),
                    Expression.Break(breakLabel)
                ),
                breakLabel
            );

            // Final block:
            // {
            //     var list = new List<Qobject>();
            //     while(...) { ... }
            //     return list;
            // }
            var block = Expression.Block(
                new[] { listVar, bufferVar },
                assignList,
                loop,
                listVar
            );

            return Expression.Lambda<Func<DbDataReader, string[], List<QObject>>>(
                block, readerParam, columnsParam
            ).Compile();
        }
    
 
        public static Func<DbDataReader, object[]> BuildBufferFiller(DbDataReader reader)
        {
            int count = reader.FieldCount;

            var readerParam = Expression.Parameter(typeof(DbDataReader), "r");
            var fld = Expression.Property(readerParam, nameof(DbDataReader.FieldCount));
            var bufferVar = Expression.Variable(typeof(object[]), "buffer");

            // buffer = new object[count];
            var assignBuffer = Expression.Assign(
                bufferVar,
                Expression.NewArrayBounds(typeof(object), fld)
            );

            // Build one assignment per column: buffer[i] = r.GetValue(i);
            var assignments = new List<Expression> { assignBuffer };
            for (int i = 0; i < count; i++)
            {
                var getValue = Expression.Call(
                    readerParam,
                    nameof(DbDataReader.GetValue),
                    typeArguments: null,
                    Expression.Constant(i)
                );

                assignments.Add(
                    Expression.Assign(
                        Expression.ArrayAccess(bufferVar, Expression.Constant(i)), getValue
                        //Expression.Convert(getValue, typeof(object))
                    )
                );
            }

            // Return buffer
            assignments.Add(bufferVar);

            // { buffer = new object[count]; buffer[0] = ...; ...; return buffer; }
            var body = Expression.Block(new[] { bufferVar }, assignments);

            return Expression.Lambda<Func<DbDataReader, object[]>>(body, readerParam).Compile();
        }
 

     
        public static Func<DbDataReader, string[], List<QObject>> BuildReader(DbDataReader schemaReader)
        {
            // Get the number of columns **once** from a schema reader
            int fieldCount = schemaReader.FieldCount;

            // Parameters: (DbDataReader r, string[] columns) =>
            var readerParam = Expression.Parameter(typeof(DbDataReader), "r");
            var columnsParam = Expression.Parameter(typeof(string[]), "columns");

            // Variables
            var listVar = Expression.Variable(typeof(List<QObject>), "list");
            var bufferVar = Expression.Variable(typeof(object[]), "buffer");
            int cnt = 1000;
            // list = new List<Qobject>()
            var ctorlst = typeof(List<QObject>).GetConstructor(new[] { typeof(int) });
            var assignList = Expression.Assign(listVar, Expression.New(ctorlst,Expression .Constant (cnt)));
            var count = Expression.Property(readerParam, nameof(DbDataReader.FieldCount));
            // Build one assignment per field: buffer[i] = r.GetValue(i);
            // We will reuse the same assignments inside the while loop
            Expression BuildBufferAssignments()
            {
                var steps = new List<Expression>
            {
                // buffer = new object[fieldCount];
                Expression.Assign(
                    bufferVar,
                    Expression.NewArrayBounds(typeof(object),count )
                )
            };

                for (int i = 0; i < fieldCount; i++)
                {
                    var getValue = Expression.Call(
                        readerParam,
                        nameof(DbDataReader.GetValue),
                        typeArguments: null,
                        Expression.Constant(i)
                    );

                    steps.Add(
                        Expression.Assign(
                            Expression.ArrayAccess(bufferVar, Expression.Constant(i)), getValue
                            //Expression.Convert(getValue, typeof(object))
                        )
                    );
                }

                return Expression.Block(steps);
            }

            // new Qobject(buffer, columns)
            var ctorQ = typeof(QObject).GetConstructor(new[] { typeof(object[]), typeof(string[]) });
            var newQobject = Expression.New(ctorQ, bufferVar, columnsParam);

            // list.Add(new Qobject(...))
            var callAdd = Expression.Call(
                listVar,
                typeof(List<QObject>).GetMethod(nameof(List<QObject>.Add)),
                newQobject
            );

            // r.Read()
            var callRead = Expression.Call(readerParam, nameof(DbDataReader.Read), null);

            // while (r.Read()) { buffer = new object[fieldCount]; buffer[0]=...; list.Add(new Qobject(...)); }
            var loopBreak = Expression.Label("LoopBreak");
            var loopBody = Expression.Loop(
                Expression.IfThenElse(
                    callRead,
                    Expression.Block(
                        BuildBufferAssignments(),
                        callAdd
                    ),
                    Expression.Break(loopBreak)
                ),
                loopBreak
            );

            // { var list = new List<Qobject>(); while(...) {...} return list; }
            var body = Expression.Block(
                new[] { listVar, bufferVar },
                assignList,
                loopBody,
                listVar
            );

            return Expression.Lambda<Func<DbDataReader, string[], List<QObject>>>(
                body, readerParam, columnsParam
            ).Compile();
        }
    }
   
    public static class DataTableReaderFactory
    {
        static readonly ConcurrentDictionary<int,
        Func<DbDataReader,  DataTable >> Cache = new();

        public static   Func<DbDataReader,  DataTable> GetMapper(DbDataReader schemaReader)
        {
            int key = schemaReader.GetHashCode (); // or better: a schema hash
            return Cache.GetOrAdd(key, _ => DataTableReaderFactory.BuildReader(schemaReader));
        }
        public static Func<DbDataReader, DataTable> GetMapperW(DbDataReader schemaReader)
        {
            int key = schemaReader.GetHashCode ()+"W".GetHashCode (); // or better: a schema hash
            return Cache.GetOrAdd(key, _ => DataTableReaderFactory.BuildReaderW(schemaReader));
        }

        public static Func<DbDataReader, DataTable> BuildReader(DbDataReader schemaReader)
        {
            int fieldCount = schemaReader.FieldCount;

            // ----- Parameters -----
            var readerParam = Expression.Parameter(typeof(DbDataReader), "r");

            // ----- Variables -----
            var dtVar = Expression.Variable(typeof(DataTable), "dt");
            var valuesVar = Expression.Variable(typeof(object[]), "values");

            // dt = new DataTable();
            var assignDt = Expression.Assign(dtVar, Expression.New(typeof(DataTable)));

            // Build DataColumn additions (one per column) inside the init block
            var initSteps = new List<Expression> { assignDt };
            for (int i = 0; i < fieldCount; i++)
            {
                string colName = schemaReader.GetName(i);

                var colExpr = Expression.New(
                    typeof(DataColumn).GetConstructor(new[] { typeof(string), typeof(Type) }),
                    Expression.Constant(colName),
                    Expression.Constant(schemaReader.GetFieldType(i))
                );

                var addColumn = Expression.Call(
                    Expression.Property(dtVar, nameof(DataTable.Columns)),
                    typeof(DataColumnCollection).GetMethod(nameof(DataColumnCollection.Add),
                                                           new[] { typeof(DataColumn) }),
                    colExpr
                );

                initSteps.Add(addColumn);
            }

            // Create a buffer for the current row: values = new object[fieldCount];
            var newArray = Expression.NewArrayBounds(typeof(object), Expression.Constant(fieldCount));
            var assignValues = Expression.Assign(valuesVar, newArray);

            // Build direct assignments: values[i] = r.GetValue(i);
            Expression BuildValueAssignments()
            {
                var steps = new List<Expression> { assignValues };
                for (int i = 0; i < fieldCount; i++)
                {
                    var getValue = Expression.Call(
                        readerParam,
                        nameof(DbDataReader.GetValue),
                        typeArguments: null,
                        Expression.Constant(i)
                    );

                    steps.Add(
                        Expression.Assign(
                            Expression.ArrayAccess(valuesVar, Expression.Constant(i)),
                            Expression.Convert(getValue, typeof(object))
                        )
                    );
                }
                return Expression.Block(steps);
            }

            // dt.Rows.Add(values);
            var addRow = Expression.Call(
                Expression.Property(dtVar, nameof(DataTable.Rows)),
                typeof(DataRowCollection).GetMethod(nameof(DataRowCollection.Add),
                                                    new[] { typeof(object[]) }),
                valuesVar
            );

            // while (r.Read()) { values[...] = r.GetValue(...); dt.Rows.Add(values); }
            var readCall = Expression.Call(readerParam, nameof(DbDataReader.Read), null);
            var loopBreak = Expression.Label("LoopBreak");
            var loop = Expression.Loop(
                Expression.IfThenElse(
                    readCall,
                    Expression.Block(BuildValueAssignments(), addRow),
                    Expression.Break(loopBreak)
                ),
                loopBreak
            );

            // Final block:
            // {
            //     var dt = new DataTable();
            //     dt.Columns.Add(...);   // once per column
            //     while (r.Read()) { ... }
            //     return dt;
            // }
            var body = Expression.Block(
                new[] { dtVar, valuesVar },
                Expression.Block(initSteps),
                loop,
                dtVar
            );

            return Expression.Lambda<Func<DbDataReader, DataTable>>(body, readerParam).Compile();
        }
   
 
        public static Func<DbDataReader, DataTable> BuildReaderW(DbDataReader schemaReader)
        {
            int fieldCount = schemaReader.FieldCount;

            var readerParam = Expression.Parameter(typeof(DbDataReader), "r");

            // Variables
            var dtVar = Expression.Variable(typeof(DataTable), "dt");
            var bufferVar = Expression.Variable(typeof(object[]), "buffer");

            // dt = new DataTable();
            var assignDt = Expression.Assign(dtVar, Expression.New(typeof(DataTable)));

            // Add columns (once)
            var initSteps = new List<Expression> { assignDt };
            for (int i = 0; i < fieldCount; i++)
            {
                string colName = schemaReader.GetName(i);
                Type colType = schemaReader.GetFieldType(i);

                var colExpr = Expression.New(
                    typeof(DataColumn).GetConstructor(new[] { typeof(string), typeof(Type) }),
                    Expression.Constant(colName),
                    Expression.Constant(colType)
                );

                var addColumn = Expression.Call(
                    Expression.Property(dtVar, nameof(DataTable.Columns)),
                    typeof(DataColumnCollection).GetMethod(nameof(DataColumnCollection.Add),
                                                           new[] { typeof(DataColumn) }),
                    colExpr
                );

                initSteps.Add(addColumn);
            }

            // buffer = new object[fieldCount];
            var assignBuffer = Expression.Assign(
                bufferVar,
                Expression.NewArrayBounds(typeof(object), Expression.Constant(fieldCount))
            );

            // r.GetValues(buffer);
            var getValuesCall = Expression.Call(
                readerParam,
                nameof(DbDataReader.GetValues),
                typeArguments: null,
                bufferVar
            );

            // dt.Rows.Add(buffer);
            var addRow = Expression.Call(
                Expression.Property(dtVar, nameof(DataTable.Rows)),
                typeof(DataRowCollection).GetMethod(nameof(DataRowCollection.Add),
                                                    new[] { typeof(object[]) }),
                bufferVar
            );

            // while (r.Read()) { r.GetValues(buffer); dt.Rows.Add(buffer); }
            var readCall = Expression.Call(readerParam, nameof(DbDataReader.Read), null);
            var loopBreak = Expression.Label("LoopBreak");
            var loop = Expression.Loop(
                Expression.IfThenElse(
                    readCall,
                    Expression.Block(getValuesCall, addRow),
                    Expression.Break(loopBreak)
                ),
                loopBreak
            );

            // Final block
            var body = Expression.Block(
                new[] { dtVar, bufferVar },
                Expression.Block(initSteps),
                assignBuffer,
                loop,
                dtVar
            );

            return Expression.Lambda<Func<DbDataReader, DataTable>>(body, readerParam).Compile();
        }
    }
 
    public static class FastReaderBuilder
    {
        
        public static Func<DbDataReader, Func<object[], T>, List<T>>
            BuildBufferedReader<T>(int fieldCount)
        {
            var dm = new DynamicMethod(
                "ReadAllBuffered_" + typeof(T).Name,
                typeof(List<T>),
                new[] { typeof(DbDataReader), typeof(Func<object[], T>) },
                typeof(T).Module,
                true
            );

            ILGenerator il = dm.GetILGenerator();

            // locals
            LocalBuilder buffer = il.DeclareLocal(typeof(object[])); // 0
            LocalBuilder list = il.DeclareLocal(typeof(List<T>));   // 1

            // buffer = new object[fieldCount]
            il.Emit(OpCodes.Ldc_I4, fieldCount);
            il.Emit(OpCodes.Newarr, typeof(object));
            il.Emit(OpCodes.Stloc, buffer);

            // list = new List<T>()
            il.Emit(OpCodes.Newobj,
                typeof(List<T>).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, list);

            // loop setup
            Label loopCheck = il.DefineLabel();
            Label loopStart = il.DefineLabel();
            il.Emit(OpCodes.Br_S, loopCheck);

            // -------- loop body --------
            il.MarkLabel(loopStart);

            // dr.GetValues(buffer)
            il.Emit(OpCodes.Ldarg_0);          // reader
            il.Emit(OpCodes.Ldloc, buffer);    // buffer
            il.Emit(OpCodes.Callvirt,
                typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetValues),
                    new[] { typeof(object[]) }));
            il.Emit(OpCodes.Pop);              // discard returned int

            // list.Add(func(buffer))
            il.Emit(OpCodes.Ldloc, list);      // list
            il.Emit(OpCodes.Ldarg_1);          // func
            il.Emit(OpCodes.Ldloc, buffer);    // buffer
            il.Emit(OpCodes.Callvirt,
                typeof(Func<object[], T>).GetMethod("Invoke"));
            il.Emit(OpCodes.Callvirt,
                typeof(List<T>).GetMethod("Add"));

            // -------- loop check --------
            il.MarkLabel(loopCheck);
            il.Emit(OpCodes.Ldarg_0);          // reader
            il.Emit(OpCodes.Callvirt,
                typeof(DbDataReader).GetMethod(nameof(DbDataReader.Read)));
            il.Emit(OpCodes.Brtrue_S, loopStart);

            // return list
            il.Emit(OpCodes.Ldloc, list);
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, Func<object[], T>, List<T>>)
                dm.CreateDelegate(typeof(Func<DbDataReader, Func<object[], T>, List<T>>));
        }
 
        /// <summary>
        /// Creates a delegate:  Func<object[], T>
        /// which maps values in 'buffer' (by index) to the corresponding properties of T.
        /// </summary>
        public static Func<object[], T> BuildMapper<T>(PropertyInfo[] props)
          
        {
            var dm = new DynamicMethod(
                "MapBuffer_" + typeof(T).Name,
                typeof(T),
                new[] { typeof(object[]) },
                typeof(FastReaderBuilder ).Module,
                true);

            ILGenerator il = dm.GetILGenerator();

            // locals
            LocalBuilder result = il.DeclareLocal(typeof(T));
            il.Emit(OpCodes.Newobj, typeof(T).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, result);

            for (int i = 0; i < props.Length; i++)
            {
                var prop = props[i];
                if (prop == null || !prop.CanWrite) continue;

                Type propType = prop.PropertyType;
                bool isNullable = propType.IsGenericType &&
                                  propType.GetGenericTypeDefinition() == typeof(Nullable<>);
                Type targetType = isNullable ? Nullable.GetUnderlyingType(propType) : propType;

                Label endIf = il.DefineLabel();

                // if (buffer[i] == DBNull.Value) goto endIf;
                il.Emit(OpCodes.Ldarg_0);              // buffer
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldelem_Ref);
                il.Emit(OpCodes.Ldsfld, typeof(DBNull).GetField(nameof(DBNull.Value)));
                il.Emit(OpCodes.Ceq);
                il.Emit(OpCodes.Brtrue_S, endIf);

                // result.Prop = (propType)Convert.ChangeType(buffer[i], targetType)
                il.Emit(OpCodes.Ldloc, result);        // result
                il.Emit(OpCodes.Ldarg_0);              // buffer
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldelem_Ref);
                il.Emit(OpCodes.Ldtoken, targetType);
                il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle)));
                il.Emit(OpCodes.Call,
                    typeof(Convert).GetMethod(nameof(Convert.ChangeType),
                        new[] { typeof(object), typeof(Type) }));

                if (targetType.IsValueType)
                    il.Emit(OpCodes.Unbox_Any, targetType);
                else
                    il.Emit(OpCodes.Castclass, targetType);

                if (isNullable)
                {
                    // new Nullable<T>((T)value)
                    ConstructorInfo ctor = propType.GetConstructor(new[] { targetType });
                    il.Emit(OpCodes.Newobj, ctor);
                }

                il.Emit(OpCodes.Callvirt, prop.GetSetMethod(true));

                il.MarkLabel(endIf);
            }

            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Ret);

            return (Func<object[], T>)dm.CreateDelegate(typeof(Func<object[], T>));
        }
    }


    #region ListofTBuilder
    public static class BufferedReaderBuilder
    {
        public static Func<object[], T> BuildMapper<T>(PropertyInfo[] props)
 
        {
            var dm = new DynamicMethod(
                "MapBufferDupFixed_" + typeof(T).Name,
                typeof(T),
                new[] { typeof(object[]) },
                typeof(T).Module,
                true);

            ILGenerator il = dm.GetILGenerator();

            // local0 : T result
            LocalBuilder result = il.DeclareLocal(typeof(T));

            // result = new T();
            il.Emit(OpCodes.Newobj, typeof(T).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, result);

            // Load result ONCE for the loop so it's always available on the stack between iterations.
            il.Emit(OpCodes.Ldloc, result);
            // stack: [ result ]

            // Common helpers
            FieldInfo dbNullValueField = typeof(DBNull).GetField(nameof(DBNull.Value));
            MethodInfo changeTypeMethod = typeof(Convert).GetMethod(nameof(Convert.ChangeType),
                new[] { typeof(object), typeof(Type) });
            MethodInfo getTypeFromHandle = typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle),
                new[] { typeof(RuntimeTypeHandle) });

            for (int i = 0; i < props.Length; i++)
            {
                var prop = props[i];
                if (prop == null || !prop.CanWrite) continue;

                MethodInfo setMethod = prop.GetSetMethod(true);
                if (setMethod == null) continue;

                Type propType = prop.PropertyType;
                bool isNullable = propType.IsGenericType &&
                                  propType.GetGenericTypeDefinition() == typeof(Nullable<>);
                Type targetType = isNullable ? Nullable.GetUnderlyingType(propType) : propType;

                Label endIf = il.DefineLabel();

                //
                //  ---- DBNull check (NO dup here) ----
                // stack: [ result ]
                il.Emit(OpCodes.Ldarg_0);              // buffer
                il.Emit(OpCodes.Ldc_I4, i);            // index
                il.Emit(OpCodes.Ldelem_Ref);           // buffer[i]
                il.Emit(OpCodes.Ldsfld, dbNullValueField);
                il.Emit(OpCodes.Ceq);                  // compare -> pushes int32
                                                       // brtrue pops the int32 and will leave the stack as it was before the compare
                il.Emit(OpCodes.Brtrue_S, endIf);

                //
                //  ---- not DBNull: perform assignment ----
                // Need: instance then value on stack. We already have [ result ]
                il.Emit(OpCodes.Dup);                  // duplicate result -> [ result, result ]

                // Push buffer[i] again for conversion
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldelem_Ref);           // buffer[i]

                // Convert.ChangeType(buffer[i], targetType)
                il.Emit(OpCodes.Ldtoken, targetType);
                il.Emit(OpCodes.Call, getTypeFromHandle);
                il.Emit(OpCodes.Call, changeTypeMethod);

                // cast/unbox to targetType
                if (targetType.IsValueType)
                    il.Emit(OpCodes.Unbox_Any, targetType);
                else
                    il.Emit(OpCodes.Castclass, targetType);

                // If Nullable<T>, construct Nullable<T>(T)
                if (isNullable)
                {
                    ConstructorInfo nullableCtor = propType.GetConstructor(new[] { targetType });
                    il.Emit(OpCodes.Newobj, nullableCtor);
                }

                il.Emit(OpCodes.Callvirt, setMethod);

                il.MarkLabel(endIf);
            }

            // Store the remaining stack copy back to local and return it
            il.Emit(OpCodes.Stloc, result);
            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Ret);

            return (Func<object[], T>)dm.CreateDelegate(typeof(Func<object[], T>));
        }
        public static Func<DbDataReader, Func<object[], T>, List<T>> BuildBufferedReader<T>(int fieldCount)
        //where T : new()
        {
            var dm = new DynamicMethod(
                "ReadBuffered_" + typeof(T).Name,
                typeof(List<T>),
                new[] { typeof(DbDataReader), typeof(Func<object[], T>) },
                typeof(BufferedReaderBuilder).Module,
                true);

            ILGenerator il = dm.GetILGenerator();

            LocalBuilder list = il.DeclareLocal(typeof(List<T>));
            LocalBuilder buffer = il.DeclareLocal(typeof(object[]));
            LocalBuilder hasRow = il.DeclareLocal(typeof(bool));

            il.Emit(OpCodes.Newobj, typeof(List<T>).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, list);

            il.Emit(OpCodes.Ldc_I4, fieldCount);
            il.Emit(OpCodes.Newarr, typeof(object));
            il.Emit(OpCodes.Stloc, buffer);

            var getValues = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetValues),
                            new[] { typeof(object[]) });
            var addMethod = typeof(List<T>).GetMethod(nameof(List<T>.Add),
                            new[] { typeof(T) });
            var invokeMap = typeof(Func<object[], T>).GetMethod("Invoke");

            Label loopCheck = il.DefineLabel();
            Label loopEnd = il.DefineLabel();

            il.MarkLabel(loopCheck);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod(nameof(DbDataReader.Read)));
            il.Emit(OpCodes.Stloc, hasRow);
            il.Emit(OpCodes.Ldloc, hasRow);
            il.Emit(OpCodes.Brfalse, loopEnd);

            // reader.GetValues(buffer)
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, buffer);
            il.Emit(OpCodes.Callvirt, getValues);
            il.Emit(OpCodes.Pop);

            // list.Add(mapper(buffer))
            il.Emit(OpCodes.Ldloc, list);
            il.Emit(OpCodes.Ldarg_1);      // mapper (passed delegate)
            il.Emit(OpCodes.Ldloc, buffer);
            il.Emit(OpCodes.Callvirt, invokeMap);
            il.Emit(OpCodes.Callvirt, addMethod);

            il.Emit(OpCodes.Br, loopCheck);

            il.MarkLabel(loopEnd);
            il.Emit(OpCodes.Ldloc, list);
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, Func<object[], T>, List<T>>)dm.CreateDelegate(
                typeof(Func<DbDataReader, Func<object[], T>, List<T>>));
        }

    }
    #endregion
    #endregion
    #region ReaderTypeBuilder
    public static class TypedMapperBuilder
        {
 
            public static Func<DbDataReader, T> BuildTypedMapper<T>(
                 DbDataReader reader,
                 PropertyInfo[] props)// where T : new()
            {
                if (reader == null) throw new ArgumentNullException(nameof(reader));
                if (props == null) throw new ArgumentNullException(nameof(props));

                var dm = new DynamicMethod(
                    "TypedMapper_" + typeof(T).Name,
                    typeof(T),
                    new[] { typeof(DbDataReader) },
                    typeof(T).Module,
                    true);

                ILGenerator il = dm.GetILGenerator();

                // local0: T result
                LocalBuilder result = il.DeclareLocal(typeof(T));

                // result = new T();
                ConstructorInfo ctorT = typeof(T).GetConstructor(Type.EmptyTypes);
                if (ctorT == null)
                    throw new InvalidOperationException($"Type {typeof(T)} must have a parameterless constructor.");
                il.Emit(OpCodes.Newobj, ctorT);
                il.Emit(OpCodes.Stloc, result);

                // helpers
                MethodInfo isDbNullMethod = typeof(DbDataReader).GetMethod(nameof(DbDataReader.IsDBNull), new[] { typeof(int) });
                MethodInfo getValueMethod = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetValue), new[] { typeof(int) });
                MethodInfo changeTypeMethod = typeof(Convert).GetMethod(nameof(Convert.ChangeType), new[] { typeof(object), typeof(Type) });
                MethodInfo getTypeFromHandle = typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), new[] { typeof(RuntimeTypeHandle) });
                FieldInfo dbNullValue = typeof(DBNull).GetField(nameof(DBNull.Value));

                int fieldCount = reader.FieldCount;

                for (int i = 0; i < fieldCount && i < props.Length; i++)
                {
                    var prop = props[i];
                    if (prop == null || !prop.CanWrite) continue;

                    MethodInfo setMethod = prop.GetSetMethod(true);
                    if (setMethod == null) continue;

                    Type propType = prop.PropertyType;
                    bool isNullable = propType.IsGenericType && propType.GetGenericTypeDefinition() == typeof(Nullable<>);
                    Type targetType = isNullable ? Nullable.GetUnderlyingType(propType) : propType;

                    Type fieldClrType = reader.GetFieldType(i);

                    // Choose a typed getter if possible based on targetType or fieldClrType
                    MethodInfo typedGetter = ChooseTypedGetter(fieldClrType) ?? ChooseTypedGetter(targetType);//?? ChooseTypedGetter(fieldClrType);
                    bool eq = ChooseTypedGetter(targetType) == ChooseTypedGetter(fieldClrType);
                    if (!eq)
                    {
                       // System.Windows.Forms.MessageBox.Show(eq.ToString() + ChooseTypedGetter(targetType) + ChooseTypedGetter(fieldClrType));
                    }
                    ;

                    Label endIf = il.DefineLabel();

                    // if (reader.IsDBNull(i)) goto endIf;
                    il.Emit(OpCodes.Ldarg_0);                   // reader
                    il.Emit(OpCodes.Ldc_I4, i);                 // index
                    il.Emit(OpCodes.Callvirt, isDbNullMethod);  // bool
                    il.Emit(OpCodes.Brtrue_S, endIf);

                    // push instance for setter
                    il.Emit(OpCodes.Ldloc, result); // instance

                    // push value: either typedGetter(reader, i) or fallback to Convert.ChangeType(reader.GetValue(i), targetType)
                    if (typedGetter != null)
                    {
                        // call reader.GetXxx(i)
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldc_I4, i);
                        il.Emit(OpCodes.Callvirt, typedGetter);

                        // If getter returns a different value-type than targetType, try to convert/cast.
                        Type getterReturn = typedGetter.ReturnType;

                        // If target is enum, or getterReturn not exactly targetType, handle conversion
                        if (targetType.IsEnum)
                        {
                            // Convert numeric to enum: first ensure numeric is same underlying type then call Enum.ToObject or unbox_any
                            // Simpler: box numeric then Convert.ChangeType to underlying then unbox_any to enum
                            // Box numeric on stack if value type
                            if (getterReturn.IsValueType)
                                il.Emit(OpCodes.Box, getterReturn);

                            // change type to enum underlying
                            Type enumUnderlying = Enum.GetUnderlyingType(targetType);
                            il.Emit(OpCodes.Ldtoken, enumUnderlying);
                            il.Emit(OpCodes.Call, getTypeFromHandle);
                            il.Emit(OpCodes.Call, changeTypeMethod);

                            // unbox_any to underlying then box to enum
                            il.Emit(OpCodes.Unbox_Any, enumUnderlying);
                            il.Emit(OpCodes.Box, enumUnderlying); // box underlying
                                                                  // Convert boxed underlying to enum with Enum.ToObject
                            il.Emit(OpCodes.Ldtoken, targetType);
                            il.Emit(OpCodes.Call, getTypeFromHandle);
                            il.Emit(OpCodes.Call, typeof(Enum).GetMethod(nameof(Enum.ToObject), new[] { typeof(Type), typeof(object) }));
                            il.Emit(OpCodes.Unbox_Any, targetType);
                        }
                        else
                        {
                            // If getter returns reference type and target is value type: unbox_any
                            if (getterReturn.IsValueType && targetType.IsValueType && getterReturn != targetType)
                            {
                                il.Emit(OpCodes.Box, getterReturn);
                                il.Emit(OpCodes.Ldtoken, targetType);
                                il.Emit(OpCodes.Call, getTypeFromHandle);
                                il.Emit(OpCodes.Call, changeTypeMethod);
                                if (targetType.IsValueType)
                                {

                                    il.Emit(OpCodes.Unbox_Any, targetType);
                                }
                                else
                                    il.Emit(OpCodes.Castclass, targetType);
                            }
                            else
                            {
                                // if getterReturn is value type and matches targetType: nothing to do (value already on stack)
                                if (getterReturn.IsValueType && getterReturn != targetType)
                                {
                                    // try to convert via Convert.ChangeType
                                    il.Emit(OpCodes.Box, getterReturn);
                                    il.Emit(OpCodes.Ldtoken, targetType);
                                    il.Emit(OpCodes.Call, getTypeFromHandle);
                                    il.Emit(OpCodes.Call, changeTypeMethod);
                                    if (targetType.IsValueType)
                                    {

                                        il.Emit(OpCodes.Unbox_Any, targetType);
                                    }
                                    else
                                    {

                                        il.Emit(OpCodes.Castclass, targetType);
                                    }
                                }
                                else if (!getterReturn.IsValueType && targetType.IsValueType)
                                {
                                    // reference -> value: castclass then unbox_any? safer to use Convert.ChangeType
                                    il.Emit(OpCodes.Castclass, typeof(object)); // ensure reference
                                    il.Emit(OpCodes.Ldtoken, targetType);
                                    il.Emit(OpCodes.Call, getTypeFromHandle);
                                    il.Emit(OpCodes.Call, changeTypeMethod);
                                    il.Emit(OpCodes.Unbox_Any, targetType);
                                }
                                else if (!getterReturn.IsValueType && !targetType.IsValueType)
                                {
                                    // both references: castclass to targetType
                                    if (getterReturn != targetType)
                                        il.Emit(OpCodes.Castclass, targetType);
                                }
                                // else exact match; do nothing
                            }
                        }
                    }
                    else
                    {
                        // fallback: object val = reader.GetValue(i); Convert.ChangeType(val, targetType)
                        il.Emit(OpCodes.Ldarg_0);
                        il.Emit(OpCodes.Ldc_I4, i);
                        il.Emit(OpCodes.Callvirt, getValueMethod); // pushes object
                        il.Emit(OpCodes.Ldtoken, targetType);
                        il.Emit(OpCodes.Call, getTypeFromHandle);
                        il.Emit(OpCodes.Call, changeTypeMethod);
                        // result of ChangeType is object; cast/unbox to targetType
                        if (targetType.IsValueType)
                            il.Emit(OpCodes.Unbox_Any, targetType);
                        else
                            il.Emit(OpCodes.Castclass, targetType);
                    }

                    // If target is Nullable<T>, construct Nullable<T>(T)
                    if (isNullable)
                    {
                        var ctorNullable = propType.GetConstructor(new[] { targetType });
                        if (ctorNullable == null)
                            throw new InvalidOperationException($"Nullable<{targetType}> ctor missing?");
                        // value is on stack; call newobj Nullable<T>(value)
                        il.Emit(OpCodes.Newobj, ctorNullable);
                    }

                    // call setter - stack: [instance, value]
                    il.Emit(OpCodes.Callvirt, setMethod);

                    // mark skip label
                    il.MarkLabel(endIf);
                    // After endIf: stack is as before assignments (nothing special)
                }

                // return result
                il.Emit(OpCodes.Ldloc, result);
                il.Emit(OpCodes.Ret);

                var del = (Func<DbDataReader, T>)dm.CreateDelegate(typeof(Func<DbDataReader, T>));
                return del;
            }

     
            private static MethodInfo ChooseTypedGetter(Type t)
            {
                if (t == null) return null;

                var rdr = typeof(DbDataReader);
                if (t == typeof(int)) return rdr.GetMethod(nameof(DbDataReader.GetInt32), new[] { typeof(int) });
                if (t == typeof(short)) return rdr.GetMethod(nameof(DbDataReader.GetInt16), new[] { typeof(int) });
                if (t == typeof(long)) return rdr.GetMethod(nameof(DbDataReader.GetInt64), new[] { typeof(int) });
                if (t == typeof(bool)) return rdr.GetMethod(nameof(DbDataReader.GetBoolean), new[] { typeof(int) });
                if (t == typeof(string)) return rdr.GetMethod(nameof(DbDataReader.GetString), new[] { typeof(int) });
                if (t == typeof(decimal)) return rdr.GetMethod(nameof(DbDataReader.GetDecimal), new[] { typeof(int) });
                if (t == typeof(double)) return rdr.GetMethod(nameof(DbDataReader.GetDouble), new[] { typeof(int) });
                if (t == typeof(float)) return rdr.GetMethod(nameof(DbDataReader.GetFloat), new[] { typeof(int) });
                if (t == typeof(DateTime)) return rdr.GetMethod(nameof(DbDataReader.GetDateTime), new[] { typeof(int) });
                if (t == typeof(Guid)) return rdr.GetMethod(nameof(DbDataReader.GetGuid), new[] { typeof(int) });
                if (t == typeof(byte)) return rdr.GetMethod(nameof(DbDataReader.GetByte), new[] { typeof(int) });
                // For byte[] prefer GetFieldValue<byte[]>, but it's generic; we will fall back to GetValue if necessary
                return null;
            }
       }
    #endregion
    #region TableBuilder
    public static class FastDataTableBuilder// 
    {      
        public static DataTable CreateSchema(DbDataReader dr,int cnt)
        {
            var dt = new DataTable();
            for (int i=0;i<cnt;i++)// p in _props)
            {
                var ty = dr.GetFieldType(i);
                dt.Columns.Add(dr.GetName (i), Nullable.GetUnderlyingType(ty) ?? ty);
            }
            return dt;
        }
        public  static Action<DbDataReader, object[]> BuildBufferFiller(DbDataReader dr)
        {
            var dm = new DynamicMethod("FillBuffer_" ,
                null, new[] { typeof(DbDataReader), typeof(object[]) },
                typeof(FastDataTableBuilder).Module, true);

            ILGenerator il = dm.GetILGenerator();
            int cnt = dr.FieldCount;
            for (int i = 0; i < cnt; i++)
            {
                //var prop = _props[i];
                var prptype = dr.GetFieldType(i);
                Label isDbNull = il.DefineLabel();
                Label end = il.DefineLabel();

                // if (reader.IsDBNull(i)) goto isDbNull
                il.Emit(OpCodes.Ldarg_0);        // reader
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt,
                    typeof(DbDataReader).GetMethod(nameof(DbDataReader.IsDBNull)));
                il.Emit(OpCodes.Brtrue_S, isDbNull);

                // buffer[i] = reader.GetXxx(i);
                il.Emit(OpCodes.Ldarg_1);        // buffer
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, GetReaderGetter(prptype ));
                if (prptype .IsValueType && Nullable.GetUnderlyingType(prptype ) == null)
                    il.Emit(OpCodes.Box, prptype );
                il.Emit(OpCodes.Stelem_Ref);
                il.Emit(OpCodes.Br_S, end);

                // buffer[i] = DBNull.Value
                il.MarkLabel(isDbNull);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldsfld, typeof(DBNull).GetField("Value"));
                il.Emit(OpCodes.Stelem_Ref);

                il.MarkLabel(end);
            }

            il.Emit(OpCodes.Ret);
            return (Action<DbDataReader, object[]>)dm.CreateDelegate(typeof(Action<DbDataReader, object[]>));
        }
        private static MethodInfo GetReaderGetter(Type t)
        {           
            if (t == null) return null;

            var rdr = typeof(DbDataReader);
            if (t == typeof(int)) return rdr.GetMethod(nameof(DbDataReader.GetInt32), new[] { typeof(int) });
            if (t == typeof(short)) return rdr.GetMethod(nameof(DbDataReader.GetInt16), new[] { typeof(int) });
            if (t == typeof(long)) return rdr.GetMethod(nameof(DbDataReader.GetInt64), new[] { typeof(int) });
            if (t == typeof(bool)) return rdr.GetMethod(nameof(DbDataReader.GetBoolean), new[] { typeof(int) });
            if (t == typeof(string)) return rdr.GetMethod(nameof(DbDataReader.GetString), new[] { typeof(int) });
            if (t == typeof(decimal)) return rdr.GetMethod(nameof(DbDataReader.GetDecimal), new[] { typeof(int) });
            if (t == typeof(double)) return rdr.GetMethod(nameof(DbDataReader.GetDouble), new[] { typeof(int) });
            if (t == typeof(float)) return rdr.GetMethod(nameof(DbDataReader.GetFloat), new[] { typeof(int) });
            if (t == typeof(DateTime)) return rdr.GetMethod(nameof(DbDataReader.GetDateTime), new[] { typeof(int) });
            if (t == typeof(Guid)) return rdr.GetMethod(nameof(DbDataReader.GetGuid), new[] { typeof(int) });
            if (t == typeof(byte)) return rdr.GetMethod(nameof(DbDataReader.GetByte), new[] { typeof(int) });
            // For byte[] prefer GetFieldValue<byte[]>, but it's generic; we will fall back to GetValue if necessary
            return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetValue), new[] { typeof(int) });



        }
        public static Func<DbDataReader, object[]> BuildRowMapper(DbDataReader reader)
        {
            var dm = new DynamicMethod(
                "ReadRowValues",
                typeof(object[]),
                new[] { typeof(DbDataReader) },
                typeof(FastDataTableBuilder).Module,
                skipVisibility: true);

            ILGenerator il = dm.GetILGenerator();
            int fieldCount = reader.FieldCount;

            // allocate object[fieldCount]
            il.Emit(OpCodes.Ldc_I4, fieldCount);
            il.Emit(OpCodes.Newarr, typeof(object));

            for (int i = 0; i < fieldCount; i++)
            {
                Label isDbNull = il.DefineLabel();
                Label end = il.DefineLabel();

                // stack: [array]
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldarg_0);          // reader
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("IsDBNull"));
                il.Emit(OpCodes.Brtrue_S, isDbNull);

                // not null -> reader.GetValue(i)
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod("GetValue"));
                il.Emit(OpCodes.Br_S, end);

                // if null -> push DBNull.Value
                il.MarkLabel(isDbNull);
                il.Emit(OpCodes.Ldsfld, typeof(DBNull).GetField("Value"));

                il.MarkLabel(end);
                // store in array
                il.Emit(OpCodes.Stelem_Ref);
            }

            // return array
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, object[]>)dm.CreateDelegate(typeof(Func<DbDataReader, object[]>));
        }
    }
    #endregion
    #region  QFasterReader
    public   static class QSMReaderBuilder
    {
        #region  firstWay
        public static List<dynamic> _ReadAll(DbDataReader rdr)
        {
            int fieldCount = rdr.FieldCount;
            string[] names = new string[fieldCount];
            Type[] types = new Type[fieldCount];

            for (int i = 0; i < fieldCount; i++)
            {
                names[i] = rdr.GetName(i);
                types[i] = rdr.GetFieldType(i);
            }
            Type dynamicType = CreateDynamicType(names, types);
            var mapper = CreateMapper(rdr, dynamicType, names, types);
            var list = new List<dynamic>();
            while (rdr.Read())
                list.Add(mapper(rdr));

            return list;
        }
        public static dynamic GetQueryData(DbDataReader rdr)
        {
            int fieldCount = rdr.FieldCount;
            string[] names = new string[fieldCount];
            Type[] types = new Type[fieldCount];

            for (int i = 0; i < fieldCount; i++)
            {
                names[i] = rdr.GetName(i);
                types[i] = rdr.GetFieldType(i);
            }


            Type dynamicType = CreateDynamicType(names, types);


            var mapper = CreateMapper(rdr, dynamicType, names, types);


            var cloner = QSMReaderBuilder.CreateCloner(dynamicType, names, types);

            return new { QType = dynamicType, Mapper = mapper ,Cloner=cloner};
        }
        public static dynamic GetQueryData(DbDataReader rdr, Type[] types, string[] names)
        {
            int fieldCount = rdr.FieldCount;
            Type dynamicType = CreateDynamicType(names, types);
            var mapper = CreateMapper(rdr, dynamicType, names, types);
            return new { QType = dynamicType, Mapper = mapper };
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Type CreateDynamicType(string[] names, Type[] types)
        {
            var asmName = new AssemblyName("QSMDynamicSqlClasses_" + Guid.NewGuid());
            var asm = AssemblyBuilder.DefineDynamicAssembly(asmName, AssemblyBuilderAccess.Run);
            var module = asm.DefineDynamicModule("Main");
            var tb = module.DefineType("QSqlRow_" + Guid.NewGuid(), TypeAttributes.Public | TypeAttributes.Class);

            for (int i = 0; i < names.Length; i++)
                tb.DefineField(names[i], types[i], FieldAttributes.Public);

            return tb.CreateType();
        }
        static MethodInfo isdbnull = typeof(DbDataReader).GetMethod(nameof(DbDataReader.IsDBNull));
        private static Func<DbDataReader, object> CreateMapper(DbDataReader rdr, Type dynamicType, string[] names, Type[] types)
        {
            int fieldCount = rdr.FieldCount;
            var dm = new DynamicMethod(
                "MapReaderToDynamic",
                typeof(object),
                new[] { typeof(DbDataReader) },
                typeof(QSMReaderBuilder).Module,
                true);

            var il = dm.GetILGenerator();
            var rowLocal = il.DeclareLocal(dynamicType);

            // row = new dynamicType();
            il.Emit(OpCodes.Newobj, dynamicType.GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, rowLocal);

            // populate fields
            for (int i = 0; i < fieldCount; i++)
            {
                Label isDbNull = il.DefineLabel();
                Label end = il.DefineLabel();

                // if (reader.IsDBNull(i)) goto isDbNull;
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt,isdbnull );
                il.Emit(OpCodes.Brtrue_S, isDbNull);

                // row.field = reader.GetXxx(i)
                il.Emit(OpCodes.Ldloc, rowLocal);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, GetReaderGetter(types[i]));
                il.Emit(OpCodes.Stfld, dynamicType.GetField(names[i]));

                il.Emit(OpCodes.Br_S, end);

                il.MarkLabel(isDbNull);
                // leave default(T)
                il.MarkLabel(end);
            }

            il.Emit(OpCodes.Ldloc, rowLocal);
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, object>)dm.CreateDelegate(typeof(Func<DbDataReader, object>));
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static MethodInfo GetReaderGetter(Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            if (t == typeof(int)) return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetInt32), new[] { typeof(int) });
            if (t == typeof(long)) return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetInt64), new[] { typeof(int) });
            if (t == typeof(short)) return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetInt16), new[] { typeof(int) });
            if (t == typeof(decimal)) return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetDecimal), new[] { typeof(int) });
            if (t == typeof(double)) return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetDouble), new[] { typeof(int) });
            if (t == typeof(float)) return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetFloat), new[] { typeof(int) });
            if (t == typeof(bool)) return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetBoolean), new[] { typeof(int) });
            if (t == typeof(DateTime)) return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetDateTime), new[] { typeof(int) });
            if (t == typeof(string)) return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetString), new[] { typeof(int) });
            if (t == typeof(byte)) return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetByte), new[] { typeof(int) });

            return typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetValue), new[] { typeof(int) });
        }

        #endregion

        #region newway
        public static List<dynamic> ReadAll(DbDataReader rdr)
        {
            int fieldCount = rdr.FieldCount;
            string[] names = new string[fieldCount];
            Type[] types = new Type[fieldCount];

            for (int i = 0; i < fieldCount; i++)
            {
                names[i] = rdr.GetName(i);
                types[i] = rdr.GetFieldType(i);
            }

            Type rowType = CreateDynamicType(names, types);
            var mapper = CreateMapper(rowType, names, types);
            var cloner = CreateCloner(rowType, names, types);

            var reusable = Activator.CreateInstance(rowType);
            var list = new List<dynamic>();

            while (rdr.Read())
            {
                mapper(rdr, reusable);
                list.Add(cloner(reusable));   // fast clone → independent object
            }

            return list;
        }
        public static  dynamic FetchQueryInfo(DbDataReader rdr, string[] names, Type[]types )
        {
             
            Type rowType = CreateDynamicType(names, types);
            var mapper = CreateMapper(rowType, names, types);
            var cloner = CreateCloner(rowType, names, types);
            var reusable = Activator.CreateInstance(rowType);

            return new { QType = rowType, QMapper = mapper, QCloner = cloner, Reusable = reusable };
        }
        public static Holder FetchQueryInfo(DbDataReader rdr)
        {
            int fieldCount = rdr.FieldCount;
            string[] names = new string[fieldCount];
            Type[] types = new Type[fieldCount];

            for (int i = 0; i < fieldCount; i++)
            {
                names[i] = rdr.GetName(i);
                types[i] = rdr.GetFieldType(i);
            }

            Type rowType = CreateDynamicType(names, types);
            var mapper = CreateMapper(rowType, names, types);
            var cloner = CreateCloner(rowType, names, types);
             
            var reusable = Activator.CreateInstance(rowType);


            return     new Holder   { Mapper   = mapper, Cloner = cloner, Reusable = reusable }; 
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Holder FetchQueryInfoQ(DbDataReader rdr)
        {
            var q = QSMReaderBuilder.GetQueryData(rdr);

            Type rowType = q.QType;
            var mapper = q.Mapper;
            var reusable = Activator.CreateInstance(rowType);
            return new Holder { QMapper = mapper, Cloner = q.Cloner, Reusable = reusable,QType =rowType  };
        }

        public static  Func <DbDataReader ,List <object >> getListBuilder(DbDataReader dr)
        { 
            var holder = FetchQueryInfo(dr);
            return BuildListReaderWithMapper(holder.Reusable, holder.Mapper, holder.Cloner);
        }
        
        private static Type CreateDynamicTypeW(string[] names, Type[] types)
        {
            var asmName = new AssemblyName("QTypeBuilder_" + Guid.NewGuid());
            var asm = AssemblyBuilder.DefineDynamicAssembly(asmName, AssemblyBuilderAccess.Run);
            var mod = asm.DefineDynamicModule("Main");
            var tb = mod.DefineType("QQueryRow_" + Guid.NewGuid(), TypeAttributes.Public);

            for (int i = 0; i < names.Length; i++)
                tb.DefineField(names[i], types[i], FieldAttributes.Public);

            return tb.CreateType();
        }

        private static Action<DbDataReader, object> CreateMapper(Type rowType, string[] names, Type[] types)
        {
            var dm = new DynamicMethod("Map", null,
                new[] { typeof(DbDataReader), typeof(object) },
                typeof(QSMReaderBuilder).Module, true);

            var il = dm.GetILGenerator();
            var rowLocal = il.DeclareLocal(rowType);

            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Castclass, rowType);
            il.Emit(OpCodes.Stloc, rowLocal);

            for (int i = 0; i < names.Length; i++)
            {
                Label isDbNull = il.DefineLabel();
                Label end = il.DefineLabel();

                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, typeof(DbDataReader).GetMethod(nameof(DbDataReader.IsDBNull)));
                il.Emit(OpCodes.Brtrue_S, isDbNull);

                il.Emit(OpCodes.Ldloc, rowLocal);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Callvirt, GetReaderGetter(types[i]));
                il.Emit(OpCodes.Stfld, rowType.GetField(names[i]));

                il.Emit(OpCodes.Br_S, end);
                il.MarkLabel(isDbNull);
                il.MarkLabel(end);
            }

            il.Emit(OpCodes.Ret);
            return (Action<DbDataReader, object>)dm.CreateDelegate(typeof(Action<DbDataReader, object>));
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public  static Func<object, object> CreateCloner(Type rowType, string[] names, Type[] types)
        {
            var dm = new DynamicMethod("Clone", typeof(object),
                new[] { typeof(object) },
                typeof(QSMReaderBuilder).Module, true);

            var il = dm.GetILGenerator();
            var srcLocal = il.DeclareLocal(rowType);
            var dstLocal = il.DeclareLocal(rowType);

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, rowType);
            il.Emit(OpCodes.Stloc, srcLocal);

            il.Emit(OpCodes.Newobj, rowType.GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, dstLocal);

            for (int i = 0; i < names.Length; i++)
            {
                il.Emit(OpCodes.Ldloc, dstLocal);
                il.Emit(OpCodes.Ldloc, srcLocal);
                il.Emit(OpCodes.Ldfld, rowType.GetField(names[i]));
                il.Emit(OpCodes.Stfld, rowType.GetField(names[i]));
            }

            il.Emit(OpCodes.Ldloc, dstLocal);
            il.Emit(OpCodes.Ret);

            return (Func<object, object>)dm.CreateDelegate(typeof(Func<object, object>));
        }

        
         
        public static Func<DbDataReader, List<object>> BuildListReaderWithMapper(
            object reusable,
            Action<DbDataReader, object> mapper,
            Func<object, object> cloner)
        {
            // holder for captured objects
            var holder = new Holder { Mapper = mapper, Cloner = cloner, Reusable = reusable };

            // create a dynamic type with a static field to hold the holder
            var holderField = CreateHolderStaticField(holder);

            // DynamicMethod: List<object> Method(DbDataReader)
            var dm = new DynamicMethod(
                "ReadAllWithAction_" + Guid.NewGuid().ToString("N"),
                typeof(List<object>),
                new[] { typeof(DbDataReader) },
                typeof(QSMReaderBuilder).Module,
                skipVisibility: true);

            var il = dm.GetILGenerator();

            // locals
            var listLocal = il.DeclareLocal(typeof(List<object>)); // 0
            var reuseLocal = il.DeclareLocal(typeof(object));      // 1

            // list = new List<object>();
            il.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, listLocal);

            // reuseLocal = holder.Reusable;
            il.Emit(OpCodes.Ldsfld, holderField);
            il.Emit(OpCodes.Ldfld, typeof(Holder).GetField(nameof(Holder.Reusable)));
            il.Emit(OpCodes.Stloc, reuseLocal);

            // method infos
            //var mRead = typeof(DbDataReader).GetMethod(nameof(DbDataReader.Read), Type.EmptyTypes);
            //var mAdd = typeof(List<object>).GetMethod(nameof(List<object>.Add), new[] { typeof(object) });
            //var mMap = typeof(Action<DbDataReader, object>).GetMethod("Invoke");
            //var mClone = typeof(Func<object, object>).GetMethod("Invoke");

            // labels
            var loopCheck = il.DefineLabel();
            var loopBody = il.DefineLabel();

            il.Emit(OpCodes.Br_S, loopCheck);

            // --- loop body ---
            il.MarkLabel(loopBody);

            // mapper(reader, reusable);
            il.Emit(OpCodes.Ldsfld, holderField);
            il.Emit(OpCodes.Ldfld, typeof(Holder).GetField(nameof(Holder.Mapper)));
            il.Emit(OpCodes.Ldarg_0);       // reader
            il.Emit(OpCodes.Ldloc, reuseLocal);
            il.Emit(OpCodes.Callvirt, mMap);

            // list.Add(cloner(reusable));
            il.Emit(OpCodes.Ldloc, listLocal); // push list
            il.Emit(OpCodes.Ldsfld, holderField);
            il.Emit(OpCodes.Ldfld, typeof(Holder).GetField(nameof(Holder.Cloner)));
            il.Emit(OpCodes.Ldloc, reuseLocal);
            il.Emit(OpCodes.Callvirt, mClone);
            il.Emit(OpCodes.Callvirt, mAdd);

            // --- loop check ---
            il.MarkLabel(loopCheck);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Callvirt, mRead);
            il.Emit(OpCodes.Brtrue_S, loopBody);

            // return list;
            il.Emit(OpCodes.Ldloc, listLocal);
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, List<object>>)dm.CreateDelegate(typeof(Func<DbDataReader, List<object>>));
        }

        private static FieldInfo CreateHolderStaticField1(Holder holder)
        {
            var asmName = new AssemblyName("HolderAsm_" + Guid.NewGuid().ToString("N"));
            var asm = AssemblyBuilder.DefineDynamicAssembly(asmName, AssemblyBuilderAccess.Run);
            var mod = asm.DefineDynamicModule("M");
            var tb = mod.DefineType("HolderContainer_" + Guid.NewGuid().ToString("N"), TypeAttributes.Public | TypeAttributes.Class);

            var fi = tb.DefineField("Instance", typeof(Holder), FieldAttributes.Public | FieldAttributes.Static);
            var created = tb.CreateType();
            var field = created.GetField("Instance");
            field.SetValue(null, holder);
            return field;
        }


        static MethodInfo mRead = typeof(DbDataReader).GetMethod(nameof(DbDataReader.Read), Type.EmptyTypes);
        static MethodInfo mAdd = typeof(List<object>).GetMethod(nameof(List<object>.Add), new[] { typeof(object) });
        static MethodInfo mMap = typeof(Action<DbDataReader, object>).GetMethod("Invoke");
        static MethodInfo mClone = typeof(Func<object, object>).GetMethod("Invoke");
        static FieldInfo clonerF = typeof(Holder).GetField(nameof(Holder.Cloner));
        static FieldInfo maperAF = typeof(Holder).GetField(nameof(Holder.Mapper ));
        static FieldInfo reuse = typeof(Holder).GetField(nameof(Holder.Reusable ));
        static FieldInfo _cloner = typeof(Holder).GetField(nameof(Holder.Cloner));
        static FieldInfo _maper = typeof(Holder).GetField(nameof(Holder.QMapper));
        //typeof(Holder).GetField(nameof(Holder.Cloner))
        public static Func<DbDataReader, Holder, List<object>> BuildListReader()
        {
            var dm = new DynamicMethod(
                "ReadAllWithHolder_" + Guid.NewGuid().ToString("N"),
                typeof(List<object>),
                new[] { typeof(DbDataReader), typeof(Holder) },
                typeof(QSMReaderBuilder ).Module,
                skipVisibility: true);

            var il = dm.GetILGenerator();

            // locals
            var listLocal = il.DeclareLocal(typeof(List<object>)); // 0
            var reuseLocal = il.DeclareLocal(typeof(object));      // 1

            // list = new List<object>();
            il.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, listLocal);

            // reuseLocal = holder.Reusable;
            il.Emit(OpCodes.Ldarg_1); // holder
            il.Emit(OpCodes.Ldfld,reuse );
            il.Emit(OpCodes.Stloc, reuseLocal);

            // method infos
            //var mRead = typeof(DbDataReader).GetMethod(nameof(DbDataReader.Read), Type.EmptyTypes);
            //var mAdd = typeof(List<object>).GetMethod(nameof(List<object>.Add), new[] { typeof(object) });
            //var mMap = typeof(Action<DbDataReader, object>).GetMethod("Invoke");
            //var mClone = typeof(Func<object, object>).GetMethod("Invoke");

            // labels
            var loopCheck = il.DefineLabel();
            var loopBody = il.DefineLabel();

            il.Emit(OpCodes.Br_S, loopCheck);

            // --- loop body ---
            il.MarkLabel(loopBody);

            // mapper(reader, reusable);
            il.Emit(OpCodes.Ldarg_1);       // holder
            il.Emit(OpCodes.Ldfld, maperAF);
            il.Emit(OpCodes.Ldarg_0);       // reader
            il.Emit(OpCodes.Ldloc, reuseLocal);
            il.Emit(OpCodes.Callvirt, mMap);

            // list.Add(cloner(reusable));
            il.Emit(OpCodes.Ldloc, listLocal);
            il.Emit(OpCodes.Ldarg_1);       // holder
            il.Emit(OpCodes.Ldfld, clonerF);
            il.Emit(OpCodes.Ldloc, reuseLocal);
            il.Emit(OpCodes.Callvirt, mClone);
            il.Emit(OpCodes.Callvirt, mAdd);

            // --- loop check ---
            il.MarkLabel(loopCheck);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Callvirt, mRead);
            il.Emit(OpCodes.Brtrue_S, loopBody);

            // return list;
            il.Emit(OpCodes.Ldloc, listLocal);
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, Holder, List<object>>)dm.CreateDelegate(
                       typeof(Func<DbDataReader, Holder, List<object>>));
        }
    
   
        public static Func<DbDataReader, List<object>> BuildListReader(
            Func<DbDataReader, object> mapper,
            Func<object, object> cloner,
            object reusable)
        {
            if (mapper == null) throw new ArgumentNullException(nameof(mapper));
            if (cloner == null) throw new ArgumentNullException(nameof(cloner));
            if (reusable == null) throw new ArgumentNullException(nameof(reusable));

            // Capture provided values inside a holder
            var holder = new Holder { QMapper = mapper, Cloner = cloner, Reusable = reusable };

            // DynamicMethod signature: List<object> Method(DbDataReader)
            var dm = new DynamicMethod(
                "ReadAll_" + Guid.NewGuid().ToString("N"),
                typeof(List<object>),
                new[] { typeof(DbDataReader) },
                typeof(QSMReaderBuilder).Module,
                skipVisibility: true);

            var il = dm.GetILGenerator();

            // locals
            var listLocal = il.DeclareLocal(typeof(List<object>)); // 0
            var reuseLocal = il.DeclareLocal(typeof(object));      // 1

            // list = new List<object>();
            il.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Stloc, listLocal);

            // reuseLocal = holder.Reusable;
            il.Emit(OpCodes.Ldarg_0); // reader
            il.Emit(OpCodes.Pop);     // discard for now to load holder
            il.Emit(OpCodes.Ldsfld, CreateHolderStaticField(holder));
            il.Emit(OpCodes.Ldfld, typeof(Holder).GetField(nameof(Holder.Reusable)));
            il.Emit(OpCodes.Stloc, reuseLocal);

            // We'll reload reader at each loop, so push it again when needed
            var mRead = typeof(DbDataReader).GetMethod(nameof(DbDataReader.Read), Type.EmptyTypes);
            var mAdd = typeof(List<object>).GetMethod(nameof(List<object>.Add), new[] { typeof(object) });
            var mMap = typeof(Func<DbDataReader, object>).GetMethod("Invoke");
            var mClone = typeof(Func<object, object>).GetMethod("Invoke");

            var loopCheck = il.DefineLabel();
            var loopBody = il.DefineLabel();

            il.Emit(OpCodes.Br_S, loopCheck);

            // --- loop body ---
            il.MarkLabel(loopBody);

            // mapper(reader);
            il.Emit(OpCodes.Ldsfld, CreateHolderStaticField(holder));
            il.Emit(OpCodes.Ldfld,_maper );
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Callvirt, mMap);
            // mapper returns object but we ignore it because we rely on reusable
            il.Emit(OpCodes.Pop);

            // list.Add(cloner(reusable));
            il.Emit(OpCodes.Ldloc, listLocal);
            il.Emit(OpCodes.Ldsfld, CreateHolderStaticField(holder));
            il.Emit(OpCodes.Ldfld, _cloner);
            il.Emit(OpCodes.Ldloc, reuseLocal);
            il.Emit(OpCodes.Callvirt, mClone);
            il.Emit(OpCodes.Callvirt, mAdd);

            // --- loop check ---
            il.MarkLabel(loopCheck);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Callvirt, mRead);
            il.Emit(OpCodes.Brtrue_S, loopBody);

            // return list;
            il.Emit(OpCodes.Ldloc, listLocal);
            il.Emit(OpCodes.Ret);

            return (Func<DbDataReader, List<object>>)dm.CreateDelegate(typeof(Func<DbDataReader, List<object>>));
        }

        public  class Holder
        {
            public Func<DbDataReader, object> QMapper;
            public Action<DbDataReader, object> Mapper;
            public Func<object, object> Cloner;
            public object Reusable;
            public Type QType;
        }

         private static FieldInfo CreateHolderStaticField(Holder holder)
        {
            var asmName = new AssemblyName("HolderAsm_" + Guid.NewGuid().ToString("N"));
            var asm = AssemblyBuilder.DefineDynamicAssembly(asmName, AssemblyBuilderAccess.Run);
            var mod = asm.DefineDynamicModule("M");
            var tb = mod.DefineType("HolderContainer_" + Guid.NewGuid().ToString("N"), TypeAttributes.Public | TypeAttributes.Class);

            var fi = tb.DefineField("Instance", typeof(Holder), FieldAttributes.Public | FieldAttributes.Static);
            var created = tb.CreateType();
            var field = created.GetField("Instance");
            field.SetValue(null, holder);
            return field;
        }
        #endregion

     public    static string GenerateClassCode(Type type, string className)
        {
            var sb = new StringBuilder();
            sb.AppendLine("public class " + className);
            sb.AppendLine("{");

            foreach (var prop in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                string propType = GetCSharpType(prop.FieldType );
                sb.AppendLine($"    public {propType} {prop.Name} {{ get; set; }}");
            }

            sb.AppendLine("}");
            return sb.ToString();
        }

        static string GetCSharpType(Type type)
        {
            // Handle Nullable<T>
            if (Nullable.GetUnderlyingType(type) is Type underlying)
                return GetCSharpType(underlying) + "?";

            // Map common types to C# keywords
            if (type == typeof(int)) return "int";
            if (type == typeof(long)) return "long";
            if (type == typeof(short)) return "short";
            if (type == typeof(byte)) return "byte";
            if (type == typeof(bool)) return "bool";
            if (type == typeof(string)) return "string";
            if (type == typeof(decimal)) return "decimal";
            if (type == typeof(double)) return "double";
            if (type == typeof(float)) return "float";
            if (type == typeof(DateTime)) return "DateTime";

            // For arrays or generics, you might add extra logic here

            return type.Name; // Fallback to type name
        }
         public static Type CreateStructType(string name, string[] fieldNames, Type[] fieldTypes)
        {
            var asm = AssemblyBuilder.DefineDynamicAssembly(
                          new AssemblyName("DynStructAsm_" + Guid.NewGuid().ToString("N")),
                          AssemblyBuilderAccess.Run);
            var mod = asm.DefineDynamicModule("Main");
            var tb = mod.DefineType(
                name,
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout,
                typeof(ValueType));

            for (int i = 0; i < fieldNames.Length; i++)
                tb.DefineField(fieldNames[i], fieldTypes[i], FieldAttributes.Public);

            return tb.CreateType();
        }

    
    }
    #endregion
}






















