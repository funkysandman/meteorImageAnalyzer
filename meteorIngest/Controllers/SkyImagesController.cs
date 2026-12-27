using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MeteorIngestAPI.Models;
using System.IO;
using System.Drawing;
using Microsoft.Azure;
using Microsoft.WindowsAzure.Storage;
using Microsoft.WindowsAzure.Storage.Blob;
using System.Text;
using System.Xml.Linq;
using Microsoft.IdentityModel.Clients.ActiveDirectory;
using Microsoft.IdentityModel.Protocols;
using System.Configuration;
using System.IO.Compression;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Hosting;

namespace meteorIngest.Controllers
{


    [Route("api/[controller]")]
    [ApiController]
    public class SkyImagesController : ControllerBase
    {
        private readonly MeteorIngestContext _context;
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<SkyImagesController> _logger;
        const bool local = true;
        private const string LegacyImageDirectory = "\\home\\site\\wwwroot\\images";

        public SkyImagesController(MeteorIngestContext context, IConfiguration configuration, IWebHostEnvironment env, ILogger<SkyImagesController> logger)
        {
            _context = context;
            _configuration = configuration;
            _env = env;
            _logger = logger;
        }

        // Order: "LocalImagePath" setting, then the legacy App Service folder if it exists on the current drive, then <content root>\images
        private string ImageDirectory
        {
            get
            {
                var configured = _configuration["LocalImagePath"];
                if (!string.IsNullOrWhiteSpace(configured))
                {
                    return Path.GetFullPath(configured, _env.ContentRootPath);
                }

                var legacy = Path.GetFullPath(LegacyImageDirectory);
                if (Directory.Exists(legacy))
                {
                    return legacy;
                }

                return Path.Combine(_env.ContentRootPath, "images");
            }
        }

        // Only plain file names are accepted so a client can't read, write or delete outside the image folder
        private bool TryGetImagePath(string filename, out string path)
        {
            path = null;
            if (string.IsNullOrWhiteSpace(filename) || filename == "." || filename == ".." || filename != Path.GetFileName(filename))
            {
                return false;
            }

            path = Path.Combine(ImageDirectory, filename);
            return true;
        }

        private CloudBlobContainer GetBlobContainer()
        {
            string storageConnection = _configuration.GetSection("myStorage").Value;
            CloudStorageAccount cloudStorageAccount = CloudStorageAccount.Parse(storageConnection);
            CloudBlobClient blobClient = cloudStorageAccount.CreateCloudBlobClient();
            return blobClient.GetContainerReference("found");
        }

        // Writes to a temp file and renames it so a failed write never leaves a partial image under the real name
        private static async Task WriteImageFileAsync(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tempPath = path + ".tmp";
            try
            {
                await System.IO.File.WriteAllBytesAsync(tempPath, data);
                System.IO.File.Move(tempPath, path, true);
            }
            catch
            {
                try
                {
                    if (System.IO.File.Exists(tempPath))
                    {
                        System.IO.File.Delete(tempPath);
                    }
                }
                catch
                {
                    // keep the original exception
                }

                throw;
            }
        }

        // Loads the stored image into skyImage.imageData; returns false if the image file/blob doesn't exist
        private async Task<bool> PopulateImageDataAsync(SkyImage skyImage)
        {
            byte[] bytes;
            if (local)
            {
                if (!TryGetImagePath(skyImage.filename, out var path) || !System.IO.File.Exists(path))
                {
                    _logger.LogWarning("Image file for SkyImage {Id} ('{Filename}') was not found in {Directory}", skyImage.skyImageId, skyImage.filename, ImageDirectory);
                    return false;
                }

                bytes = await System.IO.File.ReadAllBytesAsync(path);
            }
            else
            {
                CloudBlockBlob blockBlob = GetBlobContainer().GetBlockBlobReference(skyImage.filename);
                if (!await blockBlob.ExistsAsync())
                {
                    _logger.LogWarning("Blob for SkyImage {Id} ('{Filename}') was not found", skyImage.skyImageId, skyImage.filename);
                    return false;
                }

                using (var memStream = new MemoryStream())
                {
                    await blockBlob.DownloadToStreamAsync(memStream);
                    bytes = memStream.ToArray();
                }
            }

            skyImage.imageData ??= new ImageData { skyImageId = skyImage.skyImageId };
            skyImage.imageData.imageData = Convert.ToBase64String(bytes);
            return true;
        }

        // Best effort: the database row is already gone/committed, so failures are logged rather than thrown
        private async Task TryDeleteImageFilesAsync(string filename)
        {
            try
            {
                if (local)
                {
                    if (!TryGetImagePath(filename, out var path))
                    {
                        _logger.LogWarning("Skipping delete of image with invalid filename '{Filename}'", filename);
                        return;
                    }

                    if (System.IO.File.Exists(path))
                    {
                        System.IO.File.Delete(path);
                    }

                    var xmlPath = Path.ChangeExtension(path, ".xml");
                    if (System.IO.File.Exists(xmlPath))
                    {
                        System.IO.File.Delete(xmlPath);
                    }
                }
                else
                {
                    var container = GetBlobContainer();
                    await container.GetBlockBlobReference(filename).DeleteIfExistsAsync();
                    await container.GetBlockBlobReference(filename.Replace(".jpg", ".xml")).DeleteIfExistsAsync();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete stored image '{Filename}'; the file may be orphaned", filename);
            }
        }

        // GET: api/SkyImages
        [HttpGet]
        public async Task<ActionResult<IEnumerable<SkyImage>>> GetSkyImages()
        {

            return await _context.SkyImages.Include(c => c.detectedObjects)
                .ThenInclude(si => si.bbox).OrderBy(x => x.rank)
                .ToListAsync();

            //var imageList = _context.SkyImages
            //        .FromSqlRaw("Select * from SkyImages a order by  (select count(*) from SkyImages c where c.imageSet = a.imageSet),(select max(score) from SkyObjectDetection where skyImageId=a.skyImageId and skyObjectClass=='meteor') desc")
            //        .ToListAsync<SkyImage>();
            //return await imageList;





            //return await _context.SkyImages.Include(c => c.detectedObjects)
            //    .ThenInclude(si => si.bbox)
            //    .ToListAsync();

            //     var highScores = from si in _context.SkyImages 
            //                      (from sod in si.detectedObjects where sod.skyObjectClass == "meteor"  
            //                             select sod.score).Max();

            //     //

            //     var highScores =
            //from skyImage in skyImages
            //group student by student.Year into studentGroup
            //select new
            //{
            //    Level = studentGroup.Key,
            //    HighestScore =
            //    (from student2 in studentGroup
            //     select student2.ExamScores.Average()).Max()
            //};

            //     //


            //     foreach (var item in highScores)
            //     {
            //         Console.WriteLine($"{item.Name,-15}{item.Score}");
            //     }



        }

        [HttpGet("load/")]
        public async Task<ActionResult<IEnumerable<SkyImage>>> LoadSkyImages()
        {
            var directory = new DirectoryInfo("c:\\meteorsXML\\meteor_corpus");


            var files = directory.GetFiles("*.xml"); //.Where(file => file.LastWriteTime >= from_date && file.LastWriteTime <= to_date);
            int skyObjectId = 0;
            int resize = 512; //resize to square
            decimal xFactor = 0;
            decimal yFactor = 0;
            int bbId = 0;

            foreach (FileInfo afile in files)
            {
                if (afile != null)
                {
                    SkyImage si = new SkyImage();
                    si.detectedObjects = new List<SkyObjectDetection>();
                    string file = afile.FullName;
                    XElement boxxml = XElement.Load(afile.FullName);
                    foreach (XElement xe in boxxml.Elements())
                        if (xe.Name.ToString().ToLower() == "size")
                        {
                            foreach (XElement xeSize in xe.Elements())
                            {
                                if (xeSize.Name.ToString().ToLower() == "width")
                                {
                                    //assuming size comes before detected objects
                                    si.width = Convert.ToInt16(xeSize.Value);
                                    xFactor = 512 / Convert.ToDecimal(si.width);
                                    si.width = 512;
                                }

                                if (xeSize.Name.ToString().ToLower() == "height")
                                {
                                    si.height = Convert.ToInt16(xeSize.Value);
                                    yFactor = 512 / Convert.ToDecimal(si.height);
                                    si.height = 512;
                                }
                            }
                        }

                    // 
                    foreach (XElement xe in boxxml.Elements())
                    {


                        if (xe.Name.ToString().ToLower() == "filename")
                            si.filename = xe.Value;
                        if (xe.Name.ToString().ToLower() == "camera")
                            si.camera = xe.Value;
                        if (xe.Name.ToString().ToLower() == "date")
                            si.date = DateTime.ParseExact(xe.Value, "MM/dd/yyyy hh:mm:ss tt", null);
                        if (xe.Name == "object")
                        {
                            var newObject = new SkyObjectDetection();
                            skyObjectId = skyObjectId + 1;
                            //newObject.skyObjectID = skyObjectId;

                            foreach (XElement xe2 in xe.Elements())
                            {
                                switch (xe2.Name.ToString())
                                {
                                    case "name":
                                        newObject.skyObjectClass = xe2.Value;
                                        break;
                                    case "score":
                                        newObject.score = Convert.ToDecimal(xe2.Value);
                                        break;
                                    case "bndbox":
                                        var newBBox = new BoundingBox();
                                        bbId++;
                                        foreach (XElement xe3 in xe2.Elements())
                                        {
                                            switch (xe3.Name.ToString())
                                            {

                                                case "xmin":
                                                    newBBox.xmin = Convert.ToInt32((Convert.ToDecimal(int.Parse(xe3.Value)) * xFactor));
                                                    break;
                                                case "xmax":
                                                    newBBox.xmax = Convert.ToInt32((Convert.ToDecimal(int.Parse(xe3.Value)) * xFactor));
                                                    break;
                                                case "ymin":
                                                    newBBox.ymin = Convert.ToInt32((Convert.ToDecimal(int.Parse(xe3.Value)) * yFactor));
                                                    break;
                                                case "ymax":
                                                    newBBox.ymax = Convert.ToInt32((Convert.ToDecimal(int.Parse(xe3.Value)) * yFactor));
                                                    break;
                                                default:

                                                    break;
                                            }
                                        }
                                        //newBBox.boundingBoxId = bbId;
                                        newObject.bbox = newBBox;
                                        break;
                                    default:
                                        break;


                                }



                            }
                            si.detectedObjects.Add(newObject);


                        }

                    }
                    _context.Add(si);
                }

            }

            await _context.SaveChangesAsync();
            return NoContent();
        }




        //}

        // GET: api/SkyImages/5
        [HttpGet("{id}")]
        public async Task<ActionResult<SkyImage>> GetSkyImage(int id)
        {
            //var skyImage = await _context.SkyImages.FindAsync(id);
            var skyImage = await _context.SkyImages
                .Include(c => c.detectedObjects)
                .ThenInclude(si => si.bbox)
                .FirstOrDefaultAsync(i => i.skyImageId == id);



            if (skyImage == null)
            {
                return NotFound();
            }

            return skyImage;

        }

        // GET: api/SkyImages/5
        [HttpGet("full/{id}")]
        public async Task<ActionResult<SkyImage>> GetSkyImageWithJPG(int id)
        {
            //var skyImage = await _context.SkyImages.FindAsync(id);
            var skyImage = await _context.SkyImages
                .Include(x => x.imageData)
                .Include(c => c.detectedObjects)
                .ThenInclude(si => si.bbox)
                .FirstOrDefaultAsync(i => i.skyImageId == id);

            if (skyImage == null)
            {
                return NotFound();
            }

            if (!await PopulateImageDataAsync(skyImage))
            {
                return NotFound($"Image file for '{skyImage.filename}' was not found.");
            }

            return skyImage;
        }

        [HttpGet("fullNext/{rank}")] //only bother with unselected ones for now
        public async Task<ActionResult<SkyImage>> GetSkyImageWithJPGNext(int rank,bool allImages)
        {
            //var skyImage = await _context.SkyImages.FindAsync(id);

                 var skyImage = await _context.SkyImages
                    .Include(x => x.imageData)
                    .Include(c => c.detectedObjects)
                    .ThenInclude(si => si.bbox)
                    .Where(s => s.rank > rank && (s.selectedForTraining == false || allImages)).OrderBy(b => b.rank).FirstOrDefaultAsync();

            if (skyImage == null)
            {
                return NotFound();
            }

            if (!await PopulateImageDataAsync(skyImage))
            {
                return NotFound($"Image file for '{skyImage.filename}' was not found.");
            }

            return skyImage;
        }

        [HttpGet("fullPrev/{rank}")] //only bother with unselected ones for now
        public async Task<ActionResult<SkyImage>> GetSkyImageWithJPGPrev(int rank, bool allImages)
        {
            //var skyImage = await _context.SkyImages.FindAsync(id);
            var skyImage = await _context.SkyImages
                .Include(x => x.imageData)
                .Include(c => c.detectedObjects)
                .ThenInclude(si => si.bbox)
                .Where(s => s.rank < rank && (s.selectedForTraining == false || allImages)).OrderByDescending(b => b.rank).FirstOrDefaultAsync();

            if (skyImage == null)
            {
                return NotFound();
            }

            if (!await PopulateImageDataAsync(skyImage))
            {
                return NotFound($"Image file for '{skyImage.filename}' was not found.");
            }

            return skyImage;
        }



        // PUT: api/SkyImages/5
        // To protect from overposting attacks, please enable the specific properties you want to bind to, for
        // more details see https://aka.ms/RazorPagesCRUD.
        [HttpPut("{id}")]
        public async Task<IActionResult> PutSkyImage(int id, [FromBody] SkyImage skyImage)
        {
            if (id != skyImage.skyImageId)
            {
                return BadRequest();
            }

            _context.Entry(skyImage).State = EntityState.Modified;

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!SkyImageExists(id))
                {
                    return NotFound();
                }
                else
                {
                    throw;
                }
            }

            return NoContent();
        }

        // POST: api/SkyImages
        // To protect from overposting attacks, please enable the specific properties you want to bind to, for
        // more details see https://aka.ms/RazorPagesCRUD.


        [HttpPost]
        public async Task<ActionResult<SkyImage>> PostSkyImage([FromBody]SkyImage skyImage)
        {


            if (_context.SkyImages.Contains(skyImage))
            {
                return BadRequest();
            }

            if (!TryGetImagePath(skyImage.filename, out var imagePath))
            {
                return BadRequest("Invalid image filename.");
            }

            var si = findImage(skyImage.filename);
            if (si == null)
            {
                if (skyImage.imageData == null || string.IsNullOrEmpty(skyImage.imageData.imageData))
                {
                    return BadRequest("imageData is required for a new image.");
                }


            
            //check for image intersections
            //
            //new set or existing set
            var setID = findImageSet(skyImage);
            skyImage.imageSet = setID;

            //get file image
            byte[] imageDataByteArray;
            try
            {
                imageDataByteArray = Convert.FromBase64String(skyImage.imageData.imageData);
            }
            catch (FormatException)
            {
                return BadRequest("imageData is not valid base64.");
            }

            //When creating a stream, you need to reset the position, without it you will see that you always write files with a 0 byte length. 
            var imageDataStream = new MemoryStream(imageDataByteArray);
            imageDataStream.Position = 0;
            //
            if (local)
            {
                await WriteImageFileAsync(imagePath, imageDataByteArray);
            }
            else
            {
                //

                //save file to azure storage account
                //string storageConnection = CloudConfigurationManager.GetSetting("BlobStorageConnectionString");
                string storageConnection = _configuration.GetSection("myStorage").Value;
                CloudStorageAccount cloudStorageAccount = CloudStorageAccount.Parse(storageConnection);

                //create a block blob 
                CloudBlobClient cloudBlobClient = cloudStorageAccount.CreateCloudBlobClient();

                //create a container 
                CloudBlobContainer cloudBlobContainer = cloudBlobClient.GetContainerReference("found");

                //create a container if it is not already exists

                if (await cloudBlobContainer.CreateIfNotExistsAsync())
                {

                    await cloudBlobContainer.SetPermissionsAsync(new BlobContainerPermissions { PublicAccess = BlobContainerPublicAccessType.Blob });

                }





                CloudBlockBlob cloudBlockBlob = cloudBlobContainer.GetBlockBlobReference(skyImage.filename);
                cloudBlockBlob.Properties.ContentType = "image/jpg";

                await cloudBlockBlob.UploadFromStreamAsync(imageDataStream);
                //
                //generate xml annotation file
            }
            }
            else
            {
                //combine detections
                foreach (SkyObjectDetection sod in skyImage.detectedObjects)
                {
                    // keys are database generated; leaving them unset makes EF insert these as new rows
                    sod.skyObjectClass = "TEST:" + sod.skyObjectClass;
                    sod.skyImageId = si.skyImageId;
                    si.detectedObjects.Add(sod);
                }
              
            }
            XElement xmlTree = new XElement("annotation");


            XElement aFilename = new XElement("filename");

            aFilename.Value = skyImage.filename;
            xmlTree.Add(aFilename);
            XElement aSize = new XElement("size");
            aSize.Add(new XElement("width", skyImage.width));
            aSize.Add(new XElement("height", skyImage.height));
            aSize.Add(new XElement("depth", "1"));
            xmlTree.Add(aSize);

            foreach (SkyObjectDetection sod in skyImage.detectedObjects)
            {
                XElement anObject = new XElement("object");
                anObject.Add(new XElement("score", sod.score));
                anObject.Add(new XElement("name", sod.skyObjectClass));
                XElement bndBox = new XElement("bndbox");



                bndBox.Add(new XElement("xmin", sod.bbox.xmin));
                bndBox.Add(new XElement("ymin", sod.bbox.ymin));
                bndBox.Add(new XElement("xmax", sod.bbox.xmax));
                bndBox.Add(new XElement("ymax", sod.bbox.ymax));
                anObject.Add(bndBox);
                xmlTree.Add(anObject);


            }





            xmlTree.FirstNode.AddAfterSelf(new XElement("camera", skyImage.camera));
            xmlTree.FirstNode.AddAfterSelf(new XElement("dateTaken", skyImage.date));


            //cloudBlockBlob = cloudBlobContainer.GetBlockBlobReference(skyImage.filename.Replace(".jpg",".xml"));
            //cloudBlockBlob.Properties.ContentType = "text/xml";
            ////updload xml
            //await cloudBlockBlob.UploadTextAsync(xmlTree.ToString());


            //
            if (skyImage.imageData != null)
            {
                skyImage.imageData.imageData = "";//erase image from database
            }
            if (si!=null)
            {
                _context.SkyImages.Update(si);
                await _context.SaveChangesAsync();
                return CreatedAtAction(nameof(GetSkyImage), new { id = si.skyImageId }, si);
            }
            else {
                _context.SkyImages.Add(skyImage);
                try
                {
                    await _context.SaveChangesAsync();
                }
                catch
                {
                    // don't leave an image with no database row behind
                    await TryDeleteImageFilesAsync(skyImage.filename);
                    throw;
                }
                return CreatedAtAction(nameof(GetSkyImage), new { id = skyImage.skyImageId }, skyImage);
            }
            

            
        }
        
        //find an image by filename
        private SkyImage findImage(string file)
        {

            SkyImage si = _context.SkyImages.Where(c => c.filename == file).Include(x => x.detectedObjects)
                .ThenInclude(y => y.bbox).FirstOrDefault();
            return si;


        }
        private int findImageSet(SkyImage si)
        {
            //gather all images from the last 60 seconds with same camera
            var cutOffDate = (si.date).Subtract(new TimeSpan(0, 0, 30));

            var recentPics = _context.SkyImages.Where(c => c.camera == si.camera && (c.date > cutOffDate))
                .Include(x => x.detectedObjects)
                .ThenInclude(y => y.bbox).ToList();

            var meteors = si.detectedObjects.Where(x => x.skyObjectClass.Contains("meteor"));


            foreach (SkyImage skyI in recentPics)
            {
                //check if bounding boxes intersect
                foreach (SkyObjectDetection recentdetObj in skyI.detectedObjects)

                {
                    if (recentdetObj.skyObjectClass.Contains( "meteor"))
                    {
                        Rectangle r1 = new Rectangle(recentdetObj.bbox.xmin, recentdetObj.bbox.ymin, recentdetObj.bbox.xmax - recentdetObj.bbox.xmin, recentdetObj.bbox.ymax - recentdetObj.bbox.ymin);
                        foreach (SkyObjectDetection meteordetObj in meteors)
                        {
                            Rectangle r2 = new Rectangle(meteordetObj.bbox.xmin, meteordetObj.bbox.ymin, meteordetObj.bbox.xmax - meteordetObj.bbox.xmin, meteordetObj.bbox.ymax - meteordetObj.bbox.ymin);
                            if (r1.IntersectsWith(r2))
                            {
                                //intersection found...add to set
                                return skyI.imageSet;
                            }
                        }

                    }
                }
            }
            //no intersections
            int maxCount = 0;
            var maxImage = _context.SkyImages.OrderByDescending(u => u.imageSet).FirstOrDefault();
            if (maxImage != null)
                maxCount = maxImage.imageSet;
            maxCount++;
            return maxCount;
        }


        [HttpGet("reorder/")]
        public async Task<ActionResult> ReorderImageSet()
        {
            //gather all images from the last 60 seconds with same camera

            // images flagged for training keep their existing imageSet and rank; only unflagged images are regrouped and ranked
            foreach (SkyImage si in _context.SkyImages.Where(x => !x.selectedForTraining))
            {
                si.imageSet = -1;


            }
            await _context.SaveChangesAsync();
            var allMeteors = _context.SkyImages.Where(x => !x.selectedForTraining).Include(x => x.detectedObjects)
                .ThenInclude(y => y.bbox).OrderBy(y => y.camera).OrderBy(x => x.date);
            // start numbering after the sets already used by flagged images so set numbers don't collide
            int maxCount = (await _context.SkyImages.Where(x => x.selectedForTraining).Select(x => (int?)x.imageSet).MaxAsync() ?? 0) + 1;
            if (maxCount < 1) maxCount = 1;
            SkyImage anImage = new SkyImage();
            anImage.imageSet = 0;
            anImage.camera = "";

            foreach (SkyImage aMeteor in allMeteors)
            {
                aMeteor.imageSet = maxCount;
                DateTime minDate = aMeteor.date - new TimeSpan(0, 0, 15);
                DateTime maxDate = aMeteor.date + new TimeSpan(0, 0, 15);
                var allMeteors2 = _context.SkyImages.Where(z => !z.selectedForTraining && z.date > minDate && z.date < maxDate && z.camera == aMeteor.camera).Include(x => x.detectedObjects)
                .ThenInclude(y => y.bbox).OrderBy(y => y.camera).OrderBy(x => x.date);
                foreach (SkyImage aMeteor2 in allMeteors2)

                {
                    var meteors1 = aMeteor.detectedObjects.Where(x => x.skyObjectClass.Contains("meteor"));
                    var meteors2 = aMeteor2.detectedObjects.Where(x => x.skyObjectClass.Contains("meteor"));
                    foreach (SkyObjectDetection meteordetObj1 in meteors1)
                    {
                        foreach (SkyObjectDetection meteordetObj2 in meteors2)
                        {
                            Rectangle r1 = new Rectangle(meteordetObj1.bbox.xmin, meteordetObj1.bbox.ymin, meteordetObj1.bbox.xmax - meteordetObj1.bbox.xmin, meteordetObj1.bbox.ymax - meteordetObj1.bbox.ymin);
                            Rectangle r2 = new Rectangle(meteordetObj2.bbox.xmin, meteordetObj2.bbox.ymin, meteordetObj2.bbox.xmax - meteordetObj2.bbox.xmin, meteordetObj2.bbox.ymax - meteordetObj2.bbox.ymin);
                            if (r1.IntersectsWith(r2))
                            {
                                //probably the same object
                                if (aMeteor2.imageSet > 0)
                                {
                                    aMeteor.imageSet = aMeteor2.imageSet;
                                }
                                else
                                {
                                    aMeteor2.imageSet = aMeteor.imageSet;
                                }
                            }
                        }
                    }


                    // Rectangle r1 = new Rectangle(aMeteor.bbox.xmin, recentdetObj.bbox.ymin, recentdetObj.bbox.xmax - recentdetObj.bbox.xmin, recentdetObj.bbox.ymax - recentdetObj.bbox.ymin);

                }
                //await _context.SaveChangesAsync();
                maxCount++;
            }


            //assign rank
































            await _context.SaveChangesAsync();
            int rank = 1;
            var imageList = _context.SkyImages
                  //  .FromSqlRaw("Select * from SkyImages a order by  (select count(*) from SkyImages c where c.imageSet = a.imageSet),(select max(score) from SkyObjectDetection where skyImageId=a.skyImageId and skyObjectClass like '%meteor') desc")
                      .FromSqlRaw("Select * from SkyImages a where a.selectedForTraining = 0 order by  (select max(score) from SkyObjectDetection where skyImageId=a.skyImageId and skyObjectClass like '%meteor') desc")

                    .ToList<SkyImage>();
            foreach (SkyImage skyI in imageList)
            {
                skyI.rank = rank;
                rank++;
            }

            await _context.SaveChangesAsync();
            //no intersections



            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {

                throw;

            }



            return NoContent();
        }




        [HttpGet("generateXML/")]
        public async Task<ActionResult> GenerateXML()
        {
            CloudBlobContainer cloudBlobContainer;

            if (!local) { 
            string storageConnection = _configuration.GetSection("myStorage").Value;
            CloudStorageAccount cloudStorageAccount = CloudStorageAccount.Parse(storageConnection);

            //create a block blob 
            CloudBlobClient cloudBlobClient = cloudStorageAccount.CreateCloudBlobClient();
             cloudBlobContainer = cloudBlobClient.GetContainerReference("found");
            }
            var allMeteors = _context.SkyImages.Where(y => y.selectedForTraining == true).Include(x => x.detectedObjects)
                .ThenInclude(y => y.bbox);


            foreach (SkyImage skyImage in allMeteors)
            {
                //generate xml annotation file
                XElement xmlTree = new XElement("annotation");


                XElement aFilename = new XElement("filename");

                aFilename.Value = skyImage.filename;
                xmlTree.Add(aFilename);
                XElement aSize = new XElement("size");
                aSize.Add(new XElement("width", skyImage.width));
                aSize.Add(new XElement("height", skyImage.height));
                aSize.Add(new XElement("depth", "1"));
                xmlTree.Add(aSize);

                foreach (SkyObjectDetection sod in skyImage.detectedObjects)
                {
                    XElement anObject = new XElement("object");
                    anObject.Add(new XElement("score", sod.score));
                    anObject.Add(new XElement("name", sod.skyObjectClass));
                    XElement bndBox = new XElement("bndbox");



                    bndBox.Add(new XElement("xmin", sod.bbox.xmin));
                    bndBox.Add(new XElement("ymin", sod.bbox.ymin));
                    bndBox.Add(new XElement("xmax", sod.bbox.xmax));
                    bndBox.Add(new XElement("ymax", sod.bbox.ymax));
                    anObject.Add(bndBox);
                    xmlTree.Add(anObject);


                }





                xmlTree.FirstNode.AddAfterSelf(new XElement("camera", skyImage.camera));
                xmlTree.FirstNode.AddAfterSelf(new XElement("dateTaken", skyImage.date));

                if (!local)
                { 
                CloudBlockBlob cloudBlockBlob = cloudBlobContainer.GetBlockBlobReference(skyImage.filename.Replace(".jpg", ".xml"));
                cloudBlockBlob.Properties.ContentType = "text/xml";
                //updload xml
                await cloudBlockBlob.UploadTextAsync(xmlTree.ToString());
                }
                else
                {
                    if (!TryGetImagePath(skyImage.filename, out var imagePath))
                    {
                        _logger.LogWarning("Skipping XML for SkyImage {Id}: invalid filename '{Filename}'", skyImage.skyImageId, skyImage.filename);
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(imagePath));
                    xmlTree.Save(Path.ChangeExtension(imagePath, ".xml"));
                }

            }


            return NoContent();
        }
        //public async Task<ActionResult> GenerateXMLlocal()
        //{


        //    var allMeteors = _context.SkyImages.Include(x => x.detectedObjects)
        //        .ThenInclude(y => y.bbox);


        //    foreach (SkyImage skyImage in allMeteors)
        //    {
        //        //generate xml annotation file
        //        XElement xmlTree = new XElement("annotation");


        //        XElement aFilename = new XElement("filename");

        //        aFilename.Value = skyImage.filename;
        //        xmlTree.Add(aFilename);
        //        XElement aSize = new XElement("size");
        //        aSize.Add(new XElement("width", skyImage.width));
        //        aSize.Add(new XElement("height", skyImage.height));
        //        aSize.Add(new XElement("depth", "1"));
        //        xmlTree.Add(aSize);

        //        foreach (SkyObjectDetection sod in skyImage.detectedObjects)
        //        {
        //            XElement anObject = new XElement("object");
        //            anObject.Add(new XElement("score", sod.score));
        //            anObject.Add(new XElement("name", sod.skyObjectClass));
        //            XElement bndBox = new XElement("bndbox");



        //            bndBox.Add(new XElement("xmin", sod.bbox.xmin));
        //            bndBox.Add(new XElement("ymin", sod.bbox.ymin));
        //            bndBox.Add(new XElement("xmax", sod.bbox.xmax));
        //            bndBox.Add(new XElement("ymax", sod.bbox.ymax));
        //            anObject.Add(bndBox);
        //            xmlTree.Add(anObject);


        //        }





        //        xmlTree.FirstNode.AddAfterSelf(new XElement("camera", skyImage.camera));
        //        xmlTree.FirstNode.AddAfterSelf(new XElement("dateTaken", skyImage.date));

        //        xmlTree.Save("\\home\\site\\wwwroot\\images\\" + skyImage.filename.Replace(".jpg", ".xml"));

        //    }


        //    return NoContent();
        //}
        //[HttpGet("generateXML/")]
        //public async Task<ActionResult> GenerateZip()
        //{
        //    //gather all images from the last 60 seconds with same camera
        //    CloudStorageAccount cloudStorageAccount = CloudStorageAccount.Parse(storageConnection);

        //    //create a block blob 
        //    CloudBlobClient cloudBlobClient = cloudStorageAccount.CreateCloudBlobClient();
        //    CloudBlobContainer cloudBlobContainer = cloudBlobClient.GetContainerReference("found");


        //    string zipName = "images.zip";

        //        using (ZipArchive newFile = ZipFile.Open(zipName, ZipArchiveMode.Create))
        //        {
        //        var blobs = cloudBlobContainer.ListBlobsSegmentedAsync();

        //        foreach (var blobItem in blobs)
        //        {
        //            Console.WriteLine(blobItem.Uri);
        //        }
        //        {
        //                newFile.CreateEntryFromFile(file, System.IO.Path.GetFileName(file));
        //            }
        //        }





        //    return NoContent();
        //}
        // DELETE: api/SkyImages/5
        [HttpDelete("{id}")]
        public async Task<ActionResult<SkyImage>> DeleteSkyImage(int id)
        {
            var skyImage = await _context.SkyImages
                .Include(c => c.detectedObjects)
                .ThenInclude(si => si.bbox).FirstOrDefaultAsync(y => y.skyImageId == id);


            if (skyImage == null)
            {
                return NotFound();
            }
          
            RemoveWithBoundingBoxes(skyImage);
            await _context.SaveChangesAsync();
            await TryDeleteImageFilesAsync(skyImage.filename);

            return skyImage;
        }

        // DELETE: api/SkyImages
        [HttpDelete]
        public async Task<ActionResult<SkyImage>> DeleteAll(bool confirm = false)
        {
            if (!confirm)
            {
                return BadRequest("This deletes every image and its database record. Repeat the request with ?confirm=true to proceed.");
            }

            var images = await _context.SkyImages.Include(c => c.detectedObjects)
                .ThenInclude(v => v.bbox).ToListAsync();
            await DeleteImagesAsync(images);

            return NoContent();
        }

        // The detection -> bounding box foreign key doesn't cascade, so boxes must be removed explicitly or they are orphaned
        private void RemoveWithBoundingBoxes(SkyImage image)
        {
            foreach (var detection in image.detectedObjects ?? Enumerable.Empty<SkyObjectDetection>())
            {
                if (detection.bbox != null)
                {
                    _context.Remove(detection.bbox);
                }
            }

            _context.SkyImages.Remove(image);
        }

        // Deletes the database rows first, then the stored images, so a failed save can't leave rows pointing at deleted files
        private async Task DeleteImagesAsync(List<SkyImage> images)
        {
            var filenames = images.Select(i => i.filename).ToList();
            foreach (var image in images)
            {
                RemoveWithBoundingBoxes(image);
            }
            await _context.SaveChangesAsync();

            foreach (var filename in filenames)
            {
                await TryDeleteImageFilesAsync(filename);
            }
        }

        // DELETE: api/SkyImages
        [HttpDelete("deleteUnselected/")]
        public async Task<ActionResult<SkyImage>> DeleteUnSelected()
        {
            if (!local)
            { 

        }

            var images = await _context.SkyImages.Where(x => x.selectedForTraining == false).Include(c => c.detectedObjects)
                .ThenInclude(v => v.bbox).ToListAsync();
            await DeleteImagesAsync(images);

            return NoContent();
        }
        // DELETE: api/SkyImages
        [HttpDelete("deleteImageSet/{id}")]
        public async Task<ActionResult<SkyImage>> deleteImageSet(int id)
        {
            if (!local)
            {

            }

            var images = await _context.SkyImages.Where(x => x.imageSet==id && x.selectedForTraining==false).Include(c => c.detectedObjects)
                .ThenInclude(v => v.bbox).ToListAsync();
            await DeleteImagesAsync(images);

            return NoContent();
        }
        //[HttpPost()]
        //public string UploadFile()
        //{
        //    int iUploadedCnt = 0;

        //    // DEFINE THE PATH WHERE WE WANT TO SAVE THE FILES.
        //    string sPath = "";
        //    sPath = System.Web.Hosting.HostingEnvironment.MapPath("~/locker/");

        //    System.Web.HttpFileCollection hfc = System.Web.HttpContext.Current.Request.Files;

        //    // CHECK THE FILE COUNT.
        //    for (int iCnt = 0; iCnt <= hfc.Count - 1; iCnt++)
        //    {
        //        System.Web.HttpPostedFile hpf = hfc[iCnt];

        //        if (hpf.ContentLength > 0)
        //        {
        //            // CHECK IF THE SELECTED FILE(S) ALREADY EXISTS IN FOLDER. (AVOID DUPLICATE)
        //            if (!File.Exists(sPath + Path.GetFileName(hpf.FileName)))
        //            {
        //                // SAVE THE FILES IN THE FOLDER.
        //                hpf.SaveAs(sPath + Path.GetFileName(hpf.FileName));
        //                iUploadedCnt = iUploadedCnt + 1;
        //            }
        //        }
        //    }

        //    // RETURN A MESSAGE (OPTIONAL).
        //    if (iUploadedCnt > 0)
        //    {
        //        return iUploadedCnt + " Files Uploaded Successfully";
        //    }
        //    else
        //    {
        //        return "Upload Failed";
        //    }
        //}

        private bool SkyImageExists(int id)
        {
            return _context.SkyImages.Any(e => e.skyImageId == id);
        }
        //private string getConnectionString()
        //{
        //    var kvClient = new KeyVaultClient(AuthenticateVault);
        //    var connectStr = ConfigurationManager.ConnectionStrings["asdasd"].ConnectionString;

        //    return connectStr;

        //}
        //private Task<string> AuthenticateVault(string authority, string resource, string scope)
        //{
        //    var clientCredential = new ClientCredential("da6fd76b-6d1a-4b33-80ca-144e076771b0", "");

        //}
    }
}
