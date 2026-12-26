// Read-only logical processor queries. No code or settings are added to the game.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace EnskLocal {
    public static class Layout {
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetLogicalProcessorInformationEx(int relation,[Out] byte[] data,ref int length);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetProcessAffinityMask(IntPtr process,out UIntPtr current,out UIntPtr system);
        [DllImport("kernel32.dll")]
        static extern ushort GetActiveProcessorGroupCount();
        [DllImport("kernel32.dll")]
        static extern uint GetActiveProcessorCount(ushort group);

        public static ulong[] Masks(IntPtr handle) {
            UIntPtr current,system;
            if(!GetProcessAffinityMask(handle,out current,out system)) throw new Win32Exception();
            return new ulong[]{current.ToUInt64(),system.ToUInt64()};
        }
        static void Check(bool good,string reason) {
            if(!good) throw new InvalidOperationException(reason);
        }
        static byte[] Read(int relation,int stride) {
            int length=0;
            bool first=GetLogicalProcessorInformationEx(relation,null,ref length);
            Check(!first && Marshal.GetLastWin32Error()==122 && length>0 && length<=1048576,
                  "Cannot query topology.");
            byte[] data=new byte[length];
            if(!GetLogicalProcessorInformationEx(relation,data,ref length)) throw new Win32Exception();
            Check(length==data.Length && length%stride==0,"Unknown topology size.");
            for(int i=0;i<length;i+=stride) {
                Check(BitConverter.ToInt32(data,i)==relation && BitConverter.ToInt32(data,i+4)==stride,
                      "Unknown topology structure.");
            }
            return data;
        }
        static int Bits(ulong value) {
            int n=0;
            while(value!=0){value&=value-1;n++;}
            return n;
        }
        // Separate selection function for synthetic negative tests.
        public static ulong Select(ulong original,ulong system,ulong large,ulong small,
                                   ulong[] cores,ulong[] l2) {
            Check(original==system && system==0xFFFFFFFFUL,"Existing affinity or unexpected CPU count.");
            Check((large&small)==0 && (large|small)==system && Bits(large)==16 && Bits(small)==16,
                  "Ambiguous L3 masks.");
            Check(cores.Length==16 && l2.Length==16,"Expected 16 cores and 16 L2 caches.");
            HashSet<ulong> shared=new HashSet<ulong>(l2);
            ulong seen=0;
            foreach(ulong pair in cores) {
                Check(Bits(pair)==2 && (seen&pair)==0 && ((pair&large)==0 || (pair&small)==0)
                      && shared.Remove(pair),"Core, SMT or L2 mapping mismatch.");
                seen|=pair;
            }
            Check(seen==system && shared.Count==0,"Cannot match all logical processors.");
            return large;
        }
        public static ulong Choose(IntPtr process) {
            Check(IntPtr.Size==8 && BitConverter.IsLittleEndian && GetActiveProcessorGroupCount()==1
                  && GetActiveProcessorCount(0)==32,"Expected 32 active processors in a single group.");
            ulong[] origin=Masks(process);
            byte[] package=Read(3,48);
            Check(package.Length==48 && BitConverter.ToUInt16(package,30)==1
                  && BitConverter.ToUInt16(package,40)==0 && BitConverter.ToUInt64(package,32)==origin[1],
                  "Expected a single physical package.");
            var physical=new List<ulong>();
            byte[] cores=Read(0,48);
            for(int i=0;i<cores.Length;i+=48) {
                Check((cores[i+8]&1)==1 && BitConverter.ToUInt16(cores,i+30)==1
                      && BitConverter.ToUInt16(cores,i+40)==0,"Unexpected SMT layout.");
                physical.Add(BitConverter.ToUInt64(cores,i+32));
            }
            byte[] caches=Read(2,56);
            var pairMasks=new List<ulong>();
            ulong large=0,small=0;
            for(int i=0;i<caches.Length;i+=56) {
                Check(BitConverter.ToUInt16(caches,i+38)<=1 && BitConverter.ToUInt16(caches,i+48)==0,
                      "Unexpected cache group.");
                if(BitConverter.ToUInt32(caches,i+16)!=0)continue;
                ulong mask=BitConverter.ToUInt64(caches,i+40);
                Check(mask!=0,"Empty cache group.");
                if(caches[i+8]==2)pairMasks.Add(mask);
                if(caches[i+8]!=3)continue;
                int bytes=BitConverter.ToInt32(caches,i+12);
                if(bytes==96*1024*1024 && large==0)large=mask;
                else if(bytes==32*1024*1024 && small==0)small=mask;
                else throw new InvalidOperationException("Unrecognized L3 topology.");
            }
            return Select(origin[0],origin[1],large,small,physical.ToArray(),pairMasks.ToArray());
        }
    }
}
