using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ZhihuPet
{
    // Windows 10/11 supplies winsqlite3 with UTF-16 paths and bound parameters.
    internal sealed class ReadingArchiveDatabase : IDisposable
    {
        private IntPtr database;
        internal ReadingArchiveDatabase(string path)
        {
            try {
                Check(sqlite3_open16(path,out database));
                Check(sqlite3_busy_timeout(database,4000));
            } catch { Dispose(); throw; }
        }
        internal void Check(int result)
        {
            if (result!=0) throw new IOException("阅读档案无法读写。" +
                (database==IntPtr.Zero ? "" : Marshal.PtrToStringUni(sqlite3_errmsg16(database))));
        }
        public void Dispose()
        { if(database!=IntPtr.Zero) { sqlite3_close(database); database=IntPtr.Zero; } }
        internal void Execute(string sql,params object[] values)
        { using(var statement=Query(sql,values)) while(statement.Read()) {} }
        internal Statement Query(string sql,params object[] values)
        { return new Statement(this,sql,values); }

        internal sealed class Statement : IDisposable
        {
            private IntPtr handle;
            private readonly ReadingArchiveDatabase owner;
            internal Statement(ReadingArchiveDatabase owner,string sql,object[] values)
            {
                this.owner=owner;
                try {
                    owner.Check(sqlite3_prepare16_v2(owner.database,sql,sql.Length*2,out handle,IntPtr.Zero));
                    for(int i=0;i<values.Length;i++) {
                        object value=values[i];
                        int error=value==null ? sqlite3_bind_null(handle,i+1) : value is string ?
                            sqlite3_bind_text16(handle,i+1,(string)value,((string)value).Length*2,new IntPtr(-1)) :
                            sqlite3_bind_int64(handle,i+1,Convert.ToInt64(value));
                        owner.Check(error);
                    }
                } catch { Dispose(); throw; }
            }
            internal bool Read()
            {
                int result=sqlite3_step(handle);
                if(result==100) return true;
                if(result!=101) owner.Check(result);
                return false;
            }
            internal string Text(int column) { return Marshal.PtrToStringUni(sqlite3_column_text16(handle,column)); }
            internal long Number(int column) { return sqlite3_column_int64(handle,column); }
            public void Dispose()
            { if(handle!=IntPtr.Zero) { sqlite3_finalize(handle); handle=IntPtr.Zero; } }
        }
        private const string Lib="winsqlite3.dll";
        [DllImport(Lib, ExactSpelling=true, CharSet=CharSet.Unicode,CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_open16(string path,out IntPtr handle);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr handle);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_busy_timeout(IntPtr handle,int milliseconds);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] private static extern IntPtr sqlite3_errmsg16(IntPtr handle);
        [DllImport(Lib, ExactSpelling=true, CharSet=CharSet.Unicode,CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_prepare16_v2(IntPtr handle,string sql,int bytes,out IntPtr statement,IntPtr tail);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_bind_null(IntPtr statement,int index);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_bind_int64(IntPtr statement,int index,long value);
        [DllImport(Lib, ExactSpelling=true, CharSet=CharSet.Unicode,CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_bind_text16(IntPtr statement,int index,string value,int bytes,IntPtr destructor);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr statement);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr statement);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_text16(IntPtr statement,int column);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] private static extern long sqlite3_column_int64(IntPtr statement,int column);
    }
}
