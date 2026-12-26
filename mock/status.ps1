$mem=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting('Local\AIQuiet.v1.Status',[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read)
try {
 $read=$mem.CreateViewAccessor(0,0,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
 $len=$read.ReadInt32(0)
 if ($len -ge 0 -and $len -lt 2044) {
    $arr=New-Object 'byte[]' $len
    $null=$read.ReadArray(4,$arr,0,$len)
    [Text.Encoding]::UTF8.GetString($arr)
 }
} finally { if ($read) {$read.Dispose()} ;$mem.Dispose() }
