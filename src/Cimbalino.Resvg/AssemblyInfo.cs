using System.Runtime.CompilerServices;

// Every native call goes through source-generated LibraryImport stubs with blittable signatures,
// so the runtime's built-in marshalling is never needed: disabling it lets interop calls skip it.
[assembly: DisableRuntimeMarshalling]

// Buffers are always fully written before being read (stackalloc transforms, pooled and uninitialized arrays),
// so the JIT does not need to zero locals.
[module: SkipLocalsInit]
