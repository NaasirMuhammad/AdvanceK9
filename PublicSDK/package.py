"""CI-only packaging. Never copy repository trees or host source into the public SDK."""
from pathlib import Path
import shutil, struct

root=Path.cwd()
sdk=root/'public-sdk-package'
assert not sdk.exists()

def copy(source,dest):
    dest.parent.mkdir(parents=True,exist_ok=True)
    shutil.copyfile(source,dest)

for name in ['AdvancedK9.CalloutAPI.dll','AdvancedK9.CalloutAPI.xml']:
    copy(root/'build/public-sdk-client'/name,sdk/'lib/net48'/name)
for folder,names in {
    'Source':['Contracts.cs','K9Client.cs','CalloutDetails.cs','SearchResults.cs','AdvancedK9.CalloutAPI.csproj'],
    'Examples':['CalloutIntegration.cs','SuspectTaskGuard.cs','SearchResultsExample.cs','Examples.csproj'],
    'Docs':['API_REFERENCE.md','COOPERATION.md','SEARCH_RESULTS.md'],
    '':['README.md','LICENSE.txt']
}.items():
    for name in names:copy(root/'PublicSDK'/folder/name,sdk/folder/name)

expected={'lib/net48/AdvancedK9.CalloutAPI.dll','lib/net48/AdvancedK9.CalloutAPI.xml',
    'Source/Contracts.cs','Source/K9Client.cs','Source/CalloutDetails.cs','Source/SearchResults.cs','Source/AdvancedK9.CalloutAPI.csproj',
    'Examples/CalloutIntegration.cs','Examples/SuspectTaskGuard.cs','Examples/SearchResultsExample.cs','Examples/Examples.csproj',
    'Docs/API_REFERENCE.md','Docs/COOPERATION.md','Docs/SEARCH_RESULTS.md','README.md','LICENSE.txt'}
assert {p.relative_to(sdk).as_posix() for p in sdk.rglob('*') if p.is_file()}==expected
for path in [sdk/'lib/net48/AdvancedK9.CalloutAPI.dll']:
    data=path.read_bytes();offset=struct.unpack_from('<I',data,0x3c)[0]
    assert data[offset:offset+4]==b'PE\0\0' and struct.unpack_from('<H',data,offset+22)[0]&0x2000,path
for path in sdk.rglob('*'):
    if path.suffix=='.cs':
        text=path.read_text(encoding='utf-8')
        assert 'AdvancedK9ApiHost' not in text and 'SuspectControlApi.Publish' not in text
assert not any(p.name in {'AdvancedK9.dll','AdvancedK9.API.dll','K9Controller.cs','dlc.rpf'} for p in sdk.rglob('*'))
print('SDK allowlist validated: 16 public client/documentation/example files; no gameplay source or assets.')
