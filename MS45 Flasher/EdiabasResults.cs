using System.Collections.Generic;
using System.Linq;
using EdiabasLib;

namespace MS45_Flasher
{
    //Result parsing pulled out of MainWindow so it can be unit tested.
    //When a name appears in several result sets, the last match in (set order, then key order) wins.
    internal static class EdiabasResults
    {
        internal static string GetString(string resultName, List<Dictionary<string, EdiabasNet.ResultData>> resultSets)
        {
            string result = string.Empty;
            if (resultSets != null)
            {
                foreach (Dictionary<string, EdiabasNet.ResultData> dictionary in resultSets)
                {
                    foreach (string key in from x in dictionary.Keys
                                           orderby x
                                           select x)
                    {
                        EdiabasNet.ResultData resultData = dictionary[key];
                        if (resultData.Name == resultName && resultData.OpData is string)
                            result = (string)resultData.OpData;
                    }
                }
            }
            return result;
        }

        internal static byte[] GetByteArray(string resultName, List<Dictionary<string, EdiabasNet.ResultData>> resultSets)
        {
            byte[] result = null;
            if (resultSets != null)
            {
                foreach (Dictionary<string, EdiabasNet.ResultData> dictionary in resultSets)
                {
                    foreach (string key in from x in dictionary.Keys
                                           orderby x
                                           select x)
                    {
                        EdiabasNet.ResultData resultData = dictionary[key];
                        if (resultData.Name == resultName && resultData.OpData is byte[]) //'is' so a null OpData doesn't throw
                            result = (byte[])resultData.OpData;
                    }
                }
            }
            return result;
        }
    }
}
