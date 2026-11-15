param([string]$Model, [string]$In, [string]$Out, [string]$Shape = '1,3,320,320')
# Runs an ONNX model with Windows ML (Windows.AI.MachineLearning, part of Windows 10 1809+ and Windows 11):
# reads the input tensor as raw little-endian float32 from $In, writes the first output tensor to $Out as raw float32.
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$null = [Windows.AI.MachineLearning.LearningModel, Windows.AI.MachineLearning, ContentType = WindowsRuntime]
$null = [Windows.AI.MachineLearning.LearningModelDevice, Windows.AI.MachineLearning, ContentType = WindowsRuntime]
$null = [Windows.AI.MachineLearning.LearningModelSession, Windows.AI.MachineLearning, ContentType = WindowsRuntime]
$null = [Windows.AI.MachineLearning.LearningModelBinding, Windows.AI.MachineLearning, ContentType = WindowsRuntime]
$null = [Windows.AI.MachineLearning.TensorFloat, Windows.AI.MachineLearning, ContentType = WindowsRuntime]

$mdl = [Windows.AI.MachineLearning.LearningModel]::LoadFromFilePath($Model)
$device = [Windows.AI.MachineLearning.LearningModelDevice]::new([Windows.AI.MachineLearning.LearningModelDeviceKind]::Cpu)
$session = [Windows.AI.MachineLearning.LearningModelSession]::new($mdl, $device)
$binding = [Windows.AI.MachineLearning.LearningModelBinding]::new($session)

$bytes = [System.IO.File]::ReadAllBytes($In)
$count = [int]($bytes.Length / 4)
$data = New-Object 'single[]' $count
[System.Buffer]::BlockCopy($bytes, 0, $data, 0, $bytes.Length)
$dims = [long[]]($Shape.Split(',') | ForEach-Object { [long]$_ })
$tensor = [Windows.AI.MachineLearning.TensorFloat]::CreateFromArray($dims, $data)
$inName = @($mdl.InputFeatures | ForEach-Object { $_.Name })[0]
$outName = @($mdl.OutputFeatures | ForEach-Object { $_.Name })[0]
$binding.Bind($inName, $tensor)
$result = $session.Evaluate($binding, 'run')
$outTensor = $null
foreach ($kv in $result.Outputs) { if ($kv.Key -eq $outName) { $outTensor = $kv.Value } }
if (-not $outTensor) { throw ('Output ' + $outName + ' not found; got: ' + (($result.Outputs | ForEach-Object { $_.Key }) -join ',')) }
$view = $outTensor.GetAsVectorView()
$arr = [single[]]@($view)
$n = $arr.Length
$ob = New-Object 'byte[]' ($n * 4)
[System.Buffer]::BlockCopy($arr, 0, $ob, 0, $ob.Length)
[System.IO.File]::WriteAllBytes($Out, $ob)
@{ ok = $true; input = $inName; output = $outName; count = $n; shape = @($outTensor.Shape) } | ConvertTo-Json -Compress
