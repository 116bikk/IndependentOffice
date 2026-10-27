import { Client } from 'file:///D:/Tools/REA/app/node_modules/@modelcontextprotocol/client/dist/index.mjs';
import { StdioClientTransport } from 'file:///D:/Tools/REA/app/node_modules/@modelcontextprotocol/client/dist/stdio.mjs';
import { writeFile, mkdir } from 'node:fs/promises';
const out = 'D:/乌头汤/wpx/IndependentOffice/evidence/environment';
await mkdir(out, {recursive:true});
const transport = new StdioClientTransport({
 command:'D:/Tools/REA/runtime/node-v24.22.0-win-x64/node.exe',
 args:['D:/Tools/REA/app/node_modules/rea-agents/scripts/rea.mjs','mcp'],
 cwd:'D:/Tools/REA',
 env:{...process.env, PATH:'D:/Tools/REA/runtime/node-v24.22.0-win-x64;' + process.env.PATH},
 stderr:'pipe'
});
let diagnostic=''; transport.stderr?.on('data', chunk => {diagnostic += chunk.toString();});
const client = new Client({name:'independent-office-readiness-probe',version:'0.1.0'});
try {
 await client.connect(transport);
 let cursor, tools=[];
 do {const page=await client.listTools(cursor?{cursor}:{}); tools.push(...page.tools); cursor=page.nextCursor;} while(cursor);
 await writeFile(out+'/rea-tools.json', JSON.stringify(tools,null,2));
 const session=await client.callTool({name:'binary_session',arguments:{}});
 await writeFile(out+'/rea-session.json',JSON.stringify(session,null,2));
 const groups=session.structuredContent?.result?.tool_availability?.groups ?? [];
 await writeFile(out+'/rea-availability.json',JSON.stringify(groups,null,2));
 for(const [name,args,file] of [
  ['inspect_pe_resources',{path:'C:/Users/Admin/AppData/Local/Kingsoft/WPS Office/12.1.0.28505/office6/wps.exe'},'rea-wps-pe-resources.json'],
  ['inspect_managed_artifact',{path:'D:/乌头汤/wpx/IndependentOffice/src/IndependentOffice.Writer/bin/Release/net6.0-windows/IndependentOffice.Writer.dll',detail:'summary'},'rea-own-managed-smoke.json']
 ]) {
   const result=await client.callTool({name,arguments:args});
   await writeFile(out+'/'+file,JSON.stringify(result,null,2));
   console.log(JSON.stringify({tool:name,isError:result.isError??false,structured_keys:Object.keys(result.structuredContent??{})}));
 }
 console.log(JSON.stringify({connected:true,server:client.getServerVersion(),tool_count:tools.length,names:tools.map(t=>t.name)}));
} finally {
 await client.close();
 await writeFile(out+'/rea-mcp-stderr.txt',diagnostic);
}
