using Teigha.Runtime;
using Bricscad.ApplicationServices;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Bricscad.EditorInput;

public class AccessSpaceClass
{

    [CommandMethod("AccessSpace")]
    public static void AccessSpace()
    {
        // Get the current document and database
        Document acDoc = Application.DocumentManager.MdiActiveDocument;
        Database acCurDb = acDoc.Database;

        // Start a transaction
        using (Transaction acTrans = acCurDb.TransactionManager.StartTransaction())
        {
            // Open the Block table for read
            BlockTable acBlkTbl;
            acBlkTbl = acTrans.GetObject(acCurDb.BlockTableId,
                                         OpenMode.ForRead) as BlockTable;

            // Open the Block table record for read
            BlockTableRecord acBlkTblRec;

            // Request which table record to open
            PromptKeywordOptions pKeyOpts = new PromptKeywordOptions("");
            pKeyOpts.Message = "\nEnter which space to create the line in ";
            pKeyOpts.Keywords.Add("Model");
            pKeyOpts.Keywords.Add("Paper");
            pKeyOpts.Keywords.Add("Current");
            pKeyOpts.AllowNone = false;
            pKeyOpts.AppendKeywordsToMessage = true;

            PromptResult pKeyRes = acDoc.Editor.GetKeywords(pKeyOpts);

            if (pKeyRes.StringResult == "Model")
            {
                // Get the ObjectID for Model space from the Block table
                acBlkTblRec = acTrans.GetObject(acBlkTbl[BlockTableRecord.ModelSpace],
                                                OpenMode.ForWrite) as BlockTableRecord;
            }
            else if (pKeyRes.StringResult == "Paper")
            {
                // Get the ObjectID for Paper space from the Block table
                acBlkTblRec = acTrans.GetObject(acBlkTbl[BlockTableRecord.PaperSpace],
                                                OpenMode.ForWrite) as BlockTableRecord;
            }
            else
            {
                // Get the ObjectID for the current space from the database
                acBlkTblRec = acTrans.GetObject(acCurDb.CurrentSpaceId,
                                                OpenMode.ForWrite) as BlockTableRecord;
            }

            // Create a line that starts at 2,5 and ends at 10,7
            Line acLine = new Line(new Point3d(2, 5, 0),
                                   new Point3d(10, 7, 0));

            acLine.SetDatabaseDefaults();

            // Add the new object to the block table record and the transaction
            acBlkTblRec.AppendEntity(acLine);
            acTrans.AddNewlyCreatedDBObject(acLine, true);

            // Save the new line to the database
            acTrans.Commit();
        }
    }
}