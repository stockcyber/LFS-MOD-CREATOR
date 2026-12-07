namespace LfsModCreator.Core;

public enum LfsArchiveState { ValidToContinue, Warnings, Invalid }
public sealed record LfsArchiveCheck(string Name,string State,string Detail,string Basis);
public sealed record LfsArchiveValidationReport(string FilePath,LfsArchiveState State,IReadOnlyList<LfsArchiveCheck> Checks,string Summary);
public sealed record SevenZipTestResult(bool Available,bool Completed,bool Success,string Detail);

public interface ISevenZipIntegrityTester
{
    Task<SevenZipTestResult> TestAsync(string executablePath,string archivePath,CancellationToken token=default);
}

/// <summary>Checks observable submission-file properties; it cannot establish authorship or website approval.</summary>
public sealed class LfsArchiveValidator(ISevenZipIntegrityTester? tester=null)
{
    private readonly ISevenZipIntegrityTester? _tester=tester;
    private static readonly byte[] SevenZipSignature=[0x37,0x7A,0xBC,0xAF,0x27,0x1C];

    public async Task<LfsArchiveValidationReport> ValidateAsync(string filePath,string modName,long maximumBytes,string? integrityExecutablePath,bool originConfirmed,bool runIntegrityTest=true,CancellationToken token=default)
    {
        var checks=new List<LfsArchiveCheck>();var full=string.IsNullOrWhiteSpace(filePath)?string.Empty:Path.GetFullPath(filePath);
        var exists=full.Length>0&&File.Exists(full);Add("File exists",exists?"Passed":"Error",exists?"Selected file exists.":"The selected file does not exist.","Technical check.");
        var extension=exists&&Path.GetExtension(full).Equals(".7z",StringComparison.OrdinalIgnoreCase);Add("Extension",extension?"Passed":"Error",extension?"File extension is .7z.":"The selected file must use the .7z extension.","Submission-form file type criterion supplied for this workflow.");
        var expectedName=!string.IsNullOrWhiteSpace(modName)&&exists&&Path.GetFileName(full).Equals(modName.Trim()+".7z",StringComparison.Ordinal);Add("Name",expectedName?"Passed":"Error",expectedName?"Filename exactly matches the entered mod name plus .7z.":"Filename must exactly match the entered mod name followed by .7z.","Submission naming criterion supplied for this workflow.");
        long size=exists?new FileInfo(full).Length:0;var sizeValid=exists&&maximumBytes>0&&size<=maximumBytes;Add("Size",sizeValid?"Passed":"Error",exists?$"{size:N0} bytes; configured maximum is {maximumBytes:N0} bytes.":"Size could not be checked.","Configurable conservative limit; default is 20,000,000 bytes.");
        var signature=false;
        if(exists){try{using var stream=File.OpenRead(full);var signatureBytes=new byte[6];signature=stream.Read(signatureBytes,0,signatureBytes.Length)==signatureBytes.Length&&signatureBytes.SequenceEqual(SevenZipSignature);}catch(IOException){} }
        Add("7z signature",signature?"Passed":"Error",signature?"The standard 7z signature is present.":"The file does not contain the expected 7z signature.","Technical signature check; it does not prove who created the archive.");
        Add("Origin",originConfirmed?"Passed":"Warning",originConfirmed?"User confirmed this file came from the LFS Vehicle Editor.":"Origin is unconfirmed; the extension and signature cannot prove the archive was produced by LFS Editor.","User confirmation; provenance is not technically established.");

        if(signature&&runIntegrityTest&&extension&&expectedName&&sizeValid)
        {
            token.ThrowIfCancellationRequested();
            if(_tester is null)Add("7z integrity","Warning","No independent 7z integrity tool is configured. The signature was checked, but compressed data integrity was not verified.","No independent library or executable is bundled; the LFS Editor installation is not used.");
            else{var result=await _tester.TestAsync(integrityExecutablePath??string.Empty,full,token).ConfigureAwait(false);var status=!result.Available||!result.Completed?"Warning":result.Success?"Passed":"Error";Add("7z integrity",status,result.Detail,"Optional independently configured read-only test command.");}
        }
        else Add("7z integrity","Information",runIntegrityTest?"Skipped because a valid 7z signature was not found.":"Integrity test was not requested.","Optional technical test.");
        var state=checks.Any(c=>c.State=="Error")?LfsArchiveState.Invalid:checks.Any(c=>c.State=="Warning")?LfsArchiveState.Warnings:LfsArchiveState.ValidToContinue;
        var summary=state switch{LfsArchiveState.Invalid=>"The file fails one or more observable checks and is invalid for continuing with the form.",LfsArchiveState.Warnings=>"The file has warnings. Review them before continuing; these checks do not guarantee website approval.",_=>"The file passed the configured observable checks and can continue to the form. Website approval is not guaranteed."};
        return new(full,state,checks,summary);
        void Add(string name,string status,string detail,string basis)=>checks.Add(new(name,status,detail,basis));
    }
}
