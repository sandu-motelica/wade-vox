# Wiki pages

The sources of the [project wiki](https://github.com/sandu-motelica/wade-vox/wiki). GitHub keeps a wiki in a separate repository, which exists only after its first page is created in the browser.

1. Open the **Wiki** tab of the repository, click **Create the first page** and save it.
2. Copy the pages and publish them, from the folder that contains this repository:

   ```bash
   git clone https://github.com/sandu-motelica/wade-vox.wiki.git
   cp wade-vox/docs/wiki/{Home,Progress,Contributions,_Sidebar}.md wade-vox.wiki/
   cd wade-vox.wiki && git add . && git commit -m "docs: publish the wiki" && git push
   ```
