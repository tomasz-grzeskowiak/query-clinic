// Starts .NET in the browser and hands over the exported functions.
import { dotnet } from './_framework/dotnet.js'

const { getAssemblyExports, getConfig } = await dotnet.create()
export const engine = (await getAssemblyExports(getConfig().mainAssemblyName)).Engine
